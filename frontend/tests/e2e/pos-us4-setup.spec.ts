import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { adminHeaders } from "./support/accounts";
import {
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  expectTouchTargets,
  posViewports,
} from "./posHelpers";

// Quickstart scenarios 1 and 2 (specs/010-pos-checkout/quickstart.md), US4: accounts "Konten" and registers "Kassen".
// Runs at 360 px (phone, touch), 1024 px (touch tablet) and 1280 px (desktop) with axe and the touch-target checks.
// Names carry a random tag: the database persists across runs.

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** A 2000–2999 number nothing uses yet (asset account). The list endpoint is not paged. */
async function freeAssetNumber(
  request: APIRequestContext,
  headers: Record<string, string>,
): Promise<number> {
  const accounts = (await (await request.get("/api/proceeds-accounts", { headers })).json()) as {
    accountNumber: number;
  }[];
  const taken = new Set(accounts.map((account) => account.accountNumber));
  const free = Array.from({ length: 1000 }, (_, index) => 2000 + index).filter(
    (number) => !taken.has(number),
  );
  return free[Math.floor(Math.random() * free.length)]!;
}

async function createLocation(
  request: APIRequestContext,
  headers: Record<string, string>,
  name: string,
) {
  const response = await request.post("/api/stock-locations", { headers, data: { name } });
  expect(response.status()).toBe(201);
  return ((await response.json()) as { id: string }).id;
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US4 setup at ${viewportName}`, () => {
    test.use(config);

    test("scenario 1: Konten – asset accounts by number, the former Erlöskonten route redirects", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const headers = await adminHeaders(request);
      const number = await freeAssetNumber(request, headers);

      await signInAs(page, "admin", "/admin");
      await expect(page.getByRole("main").getByRole("link", { name: /^Konten/ })).toBeVisible();
      await expect(page.getByRole("main").getByRole("link", { name: /^Kassen/ })).toBeVisible();

      await page.goto("/admin/erloeskonten?as=admin");
      await expect.poll(() => new URL(page.url()).pathname).toBe("/admin/konten");
      await expect(page).toHaveTitle(/Konten – KILIAN/);

      await page.getByRole("button", { name: /hinzufügen/ }).click();
      const dialog = page.getByRole("dialog");
      const numberField = dialog.getByRole("textbox", { name: t("proceedsAccounts.form.number") });
      await numberField.fill(String(number));
      await expect(dialog.getByText(t("accounts.type.asset"))).toBeVisible();
      await expect(dialog.getByRole("combobox", { name: t("accounts.form.taxRate") })).toHaveCount(
        0,
      );
      await dialog
        .getByRole("textbox", { name: t("proceedsAccounts.form.name") })
        .fill(`E2E Kasse ${tag}`);
      await dialog.getByRole("button", { name: "Speichern" }).click();
      await expect(dialog).toHaveCount(0);
      await expect(page.getByRole("row", { name: new RegExp(`${number}`) })).toContainText(
        t("accounts.type.asset"),
      );

      await page.getByRole("radio", { name: t("accounts.filter.asset") }).click();
      await expect(page.getByRole("row", { name: new RegExp(`${number}`) })).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });

    test("scenario 2: two registers on one location and account, duplicate name refused, location deactivation refused", async ({
      page,
      request,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      const headers = await adminHeaders(request);
      await createLocation(request, headers, `E2E Laden ${tag}`);
      const number = await freeAssetNumber(request, headers);
      const accountResponse = await request.post("/api/proceeds-accounts", {
        headers,
        data: { accountNumber: number, name: `E2E Kasse Konto ${tag}` },
      });
      expect(accountResponse.status()).toBe(201);

      await signInAs(page, "admin", "/admin/kassen");
      await expect(
        page.getByRole("heading", { level: 1, name: t("registers.title") }),
      ).toBeVisible();

      for (const name of [`E2E Kasse 1 ${tag}`, `E2E Kasse 2 ${tag}`]) {
        await page.getByRole("button", { name: t("registers.add") }).click();
        const dialog = page.getByRole("dialog");
        await dialog.getByRole("textbox", { name: t("registers.form.name") }).fill(name);
        await dialog.getByRole("combobox", { name: t("registers.form.location") }).click();
        await page.getByRole("option", { name: `E2E Laden ${tag}` }).click();
        await dialog.getByRole("combobox", { name: t("registers.form.account") }).click();
        await page.getByRole("option", { name: new RegExp(`${number}`) }).click();
        await dialog.getByRole("button", { name: "Speichern" }).click();
        await expect(dialog).toHaveCount(0);
        await expect(page.getByRole("row", { name: new RegExp(name) })).toContainText("0,00 €");
      }

      await page.getByRole("button", { name: t("registers.add") }).click();
      const duplicate = page.getByRole("dialog");
      await duplicate
        .getByRole("textbox", { name: t("registers.form.name") })
        .fill(`  e2e kasse 1 ${tag} `);
      await duplicate.getByRole("combobox", { name: t("registers.form.location") }).click();
      await page.getByRole("option", { name: `E2E Laden ${tag}` }).click();
      await duplicate.getByRole("combobox", { name: t("registers.form.account") }).click();
      await page.getByRole("option", { name: new RegExp(`${number}`) }).click();
      await duplicate.getByRole("button", { name: "Speichern" }).click();
      await expect(duplicate.getByText(t("registers.refusal.nameTaken"))).toBeVisible();
      await duplicate.getByRole("button", { name: t("common.cancel") }).click();

      await page.goto(`/admin/lagerorte?as=admin`);
      await page.getByRole("link", { name: `E2E Laden ${tag}` }).click();
      await page.getByRole("button", { name: /deaktivieren/ }).click();
      const confirm = page.getByRole("dialog");
      await confirm.getByRole("button", { name: /deaktivieren/ }).click();
      await expect(
        confirm.getByText(
          new RegExp(
            `E2E Kasse 1 ${tag}.*E2E Kasse 2 ${tag}|E2E Kasse 2 ${tag}.*E2E Kasse 1 ${tag}`,
          ),
        ),
      ).toBeVisible();

      await expectNoHorizontalOverflow(page);
      await expectTouchTargets(page);
      await expectNoAxeViolations(page);
    });
  });
}
