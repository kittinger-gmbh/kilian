import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import {
  checkFiscalConnectionNow,
  ensureCompanyProfile,
  ensureReceiptPrinter,
  ensureRksvCategories,
  setFiscalCloud,
} from "./support/fiscal";
import { expectNoAxeViolations, expectNoHorizontalOverflow, seedPosData } from "./posHelpers";

// Feature 012 (fiscalization and receipts), US2: the set-up of a register (specs/012-fiscalization-receipts/tasks.md T064;
// contracts/ui-routes.md "Admin: Kassa › Fiskalisierung"). A register that is not fiscalized is refused by the sales and the
// card start (API, 409 notFiscalized) and the sales screen shows the blocking banner. Admin then works the guide of the
// "Fiskalisierung" tab: a malformed queue id is refused at the field, a queue connects and shows the Kassen-ID, the SCU and
// the Kassa steps are marked, the start receipt is created after its confirmation and printed on the shared receipt printer
// (the print is found by the register name in the fake's document name), the start receipt is marked checked, and the
// Kassa reads "In Betrieb". The 360 px phone project and the 1280 px desktop project run the same flow, with axe and the
// overflow check.
//
// Not covered here: `queueUnknown`. The fake fiskaltrust cloud (FakeFiscalCloud) answers every queue id, so the refusal
// cannot be produced end to end; `queueInUse` and the UUID validation are covered instead.
//
// The status "fiskaltrust: Verbunden" of the tab is checked in the first test. Two more tests switch the fake cloud to
// `credentialsRejected` and `unreachable` (both `@printer-state`: the fake is one state per app instance) and check the
// status text of each; they restore `ok` afterwards.
//
// Names carry a random tag: the database persists across runs, and the two projects run in parallel. The company data and
// the shared receipt printer are set up by `ensureCompanyProfile` and `ensureReceiptPrinter` (shared with the other specs).

async function signInAs(page: Page, path: string, persona: string) {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** The fiskaltrust status line of the tab (`role="status"`, FR-047); the register status line has other texts. */
const connectionStatus = (page: Page) =>
  page.getByRole("status").filter({ hasText: /^fiskaltrust: / });

/** The step of the guide whose heading has this title (each step is a list item with an h3 heading). */
const step = (page: Page, title: string) =>
  page.locator("li").filter({ has: page.getByRole("heading", { name: title, exact: true }) });

test.describe("US2 fiscalization set-up (feature 012)", () => {
  test("an unfiscalized register is refused, the five steps put it in operation, the start receipt prints", async ({
    page,
    request,
  }) => {
    const tag = `${Date.now().toString(36)}${Math.floor(Math.random() * 1000).toString(36)}`;
    const registerName = `E2E Kasse Einrichtung ${tag}`;
    const headers = await adminHeaders(request);

    // Set-up as Admin: a location and an asset account (the seeded data of a sales scenario; its own register is put into
    // operation and is not used here), the company data and the shared receipt printer. The register under test is new.
    const seed = await seedPosData(request, tag);
    await ensureCompanyProfile(request, headers);
    await ensureRksvCategories(request, headers);
    const printerId = await ensureReceiptPrinter(request, headers);
    const created = await request.post("/api/registers", {
      headers,
      data: {
        name: registerName,
        locationId: seed.locationId,
        accountId: seed.assetAccountId,
        receiptPrinterId: printerId,
      },
    });
    expect(created.status(), "/api/registers").toBe(201);
    const registerId = ((await created.json()) as { id: string }).id;

    // 1. The register refuses a sale and a card start while it is not fiscalized (the gate, 409 notFiscalized).
    const saleBody = {
      id: crypto.randomUUID(),
      paymentMethod: "cash",
      lines: [
        {
          articleId: seed.articles[0]!.id,
          count: 1,
          unitPrice: seed.articles[0]!.sellingPrice,
        },
      ],
    };
    const sale = await request.post(`/api/pos/registers/${registerId}/sales`, {
      headers,
      data: saleBody,
    });
    const saleText = await sale.text();
    expect(sale.status(), `sale of an unfiscalized register: ${saleText}`).toBe(409);
    expect(saleText).toContain("notFiscalized");
    const card = await request.post(`/api/pos/registers/${registerId}/card-payment`, {
      headers,
      data: { sale: { id: saleBody.id, lines: saleBody.lines }, cashPart: 0 },
    });
    const cardText = await card.text();
    expect(card.status(), `card start of an unfiscalized register: ${cardText}`).toBe(409);
    expect(cardText).toContain("notFiscalized");

    // The sales screen shows the blocking banner.
    await signInAs(page, `/kassa/${registerId}`, "admin");
    await expect(
      page.getByText(t("pos.select.banner.notFiscalized"), { exact: false }),
    ).toBeVisible();
    await expectNoAxeViolations(page);

    // 2. The Fiskalisierung tab: the status line reads "Nicht fiskalisiert".
    await signInAs(page, `/admin/kassen/${registerId}/fiskalisierung`, "admin");
    await expect(page.getByText(t("fiscal.status.notFiscalized"), { exact: true })).toBeVisible();
    await expectNoHorizontalOverflow(page);

    // Step 1: a malformed queue id is refused at the field and nothing is connected.
    const connect = step(page, t("fiscal.setup.step1.title")).getByRole("button", {
      name: t("fiscal.setup.connect"),
      exact: true,
    });
    const queueField = page.getByRole("textbox", { name: t("fiscal.setup.queueId"), exact: true });
    await queueField.fill("keine-uuid");
    await connect.click();
    await expect(page.getByTestId("fiscal-queue-error")).toHaveText(
      t("fiscal.setup.queueIdInvalid"),
    );
    await expect(page.getByText(/^Verbunden\. Kassen-ID:/)).toHaveCount(0);

    // A valid queue id connects: the Kassen-ID of the fake fiskaltrust cloud (KILIAN-TEST-1) is shown.
    await queueField.fill(crypto.randomUUID());
    await connect.click();
    await expect(
      step(page, t("fiscal.setup.step1.title")).getByText(
        t("fiscal.setup.step1.connected", { id: "KILIAN-TEST-1" }),
        { exact: true },
      ),
    ).toBeVisible();
    await expect(page.getByText("KILIAN-TEST-1", { exact: false }).first()).toBeVisible();

    // The fiskaltrust status line of the tab reads "Verbunden" (the fake cloud answers ok; the status is checked when the tab
    // opens, at most once a minute).
    await expect(connectionStatus(page)).toHaveText(
      /^fiskaltrust: Verbunden \(zuletzt geprüft .+\)$/,
    );

    // Step 2: the signature device is marked as registered (the SCU step is shared; it may already be done).
    const scuStep = step(page, t("fiscal.setup.step2.title"));
    const scuMark = scuStep.getByRole("button", { name: t("fiscal.setup.markDone"), exact: true });
    if (await scuMark.isVisible()) await scuMark.click();
    await expect(scuStep.getByText(/^Erledigt am /)).toBeVisible();

    // Step 3: the Kassa is registered in FinanzOnline.
    const fonStep = step(page, t("fiscal.setup.step3.title"));
    await expect(
      fonStep.getByText(t("fiscal.setup.registerId", { id: "KILIAN-TEST-1" }), { exact: true }),
    ).toBeVisible();
    const fonMark = fonStep.getByRole("button", { name: t("fiscal.setup.markDone"), exact: true });
    await fonMark.click();
    await expect(fonStep.getByText(/^Erledigt am /)).toBeVisible();

    // Step 4: the start receipt is created after the confirmation and printed (the status bar follows the print).
    const startStep = step(page, t("fiscal.setup.step4.title"));
    const startButton = startStep.getByRole("button", {
      name: t("fiscal.setup.startReceipt.create"),
      exact: true,
    });
    await expect(startButton).toBeEnabled();
    await startButton.click();
    const confirm = page.getByRole("alertdialog", {
      name: t("fiscal.setup.startReceipt.confirmTitle"),
    });
    await confirm
      .getByRole("button", { name: t("fiscal.setup.startReceipt.create"), exact: true })
      .click();
    await expect(confirm).toHaveCount(0);
    await expect(startStep.getByText(/^Startbeleg .+ erstellt am /)).toBeVisible();
    await expect(page.getByText(/^Startbeleg .+ gedruckt\.$/)).toBeVisible({ timeout: 20_000 });

    // The fake receipt printer recorded the print: its document name carries the register's name.
    await expect
      .poll(
        async () => {
          const body = (await (
            await request.get(`/api/test/printers/${printerId}/prints`)
          ).json()) as { prints: { documentName: string }[] };
          return body.prints.some((print) => print.documentName.endsWith(` ${registerName}`));
        },
        { timeout: 20_000 },
      )
      .toBe(true);

    // Step 5: the start receipt is checked with the BMF app and marked as done; the Kassa is in operation.
    const checkStep = step(page, t("fiscal.setup.step5.title"));
    await checkStep
      .getByRole("button", { name: t("fiscal.setup.startReceipt.checked"), exact: true })
      .click();
    await expect(checkStep.getByText(/^Erledigt am /)).toBeVisible();
    await expect(page.getByText(t("fiscal.status.inOperation"), { exact: true })).toBeVisible();

    // After a reload the queue is read-only (the start receipt exists) and the state holds.
    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(queueField).toHaveAttribute("readonly", "");
    await expect(page.getByText(t("fiscal.status.inOperation"), { exact: true })).toBeVisible();

    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });
});

test.describe("fiskaltrust status of the Fiskalisierung tab (feature 012, FR-047, FR-048)", () => {
  // The fake cloud is one state per app instance: the tests carry `@printer-state` and run alone (playwright.config.ts).
  test.afterEach(async ({ request }) => {
    await setFiscalCloud(request, await adminHeaders(request), "ok");
  });

  test("@printer-state rejected credentials show the error status, the cloud not answering shows the outage hint", async ({
    page,
    request,
  }) => {
    // Each switch waits for the once-a-minute status check (checkFiscalConnectionNow): up to two minutes in all.
    test.setTimeout(240_000);
    const tag = Math.random().toString(36).slice(2, 8);
    const seed = await seedPosData(request, tag);
    const headers = await adminHeaders(request);
    const tab = `/admin/kassen/${seed.registerId}/fiskalisierung`;

    // The cloud rejects the cashbox id or the token (401): "Zugangsdaten abgelehnt", with the time of the check.
    await setFiscalCloud(request, headers, "credentialsRejected");
    await checkFiscalConnectionNow(request, headers);
    await signInAs(page, tab, "admin");
    await expect(connectionStatus(page)).toHaveText(
      /^fiskaltrust: Zugangsdaten abgelehnt \(zuletzt geprüft .+\)$/,
    );
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);

    // The cloud does not answer at all: "Nicht erreichbar seit", with the hint that the receipts print as outage receipts.
    await setFiscalCloud(request, headers, "unreachable");
    await checkFiscalConnectionNow(request, headers);
    await signInAs(page, tab, "admin");
    await expect(connectionStatus(page)).toHaveText(
      /^fiskaltrust: Nicht erreichbar seit .+\. Belege werden als Ausfallbelege gedruckt und später signiert\.$/,
    );
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });
});
