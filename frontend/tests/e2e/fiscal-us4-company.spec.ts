import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";

// Feature 012 (fiscalization and receipts), US4: the company data for receipts (specs/012-fiscalization-receipts/
// tasks.md T030; contracts/ui-routes.md). Admin opens "Firmendaten" from the admin tile, sees the incomplete banner on
// a fresh database, is refused an empty name, fills in the data, applies a logo, sees the receipt preview, saves,
// reloads and sees the data and the tile "Vollständig". A User gets no tile and the forbidden page.
//
// The company data are one record per database, so the flow mutates shared state: it runs in the phone project only
// (360 px), which keeps the phone and desktop projects from saving over each other. The User test is read-only and
// runs in both projects. Runs against the container in environment E2E with the test-auth adapter (`?as=admin|user`).

const LOGO_FILE = decodeURIComponent(new URL("fixtures/logo.png", import.meta.url).pathname);

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** The receipt picture was decoded: a broken image (for example one that the CSP blocks) is "visible" too, but 0 px wide. */
async function expectPreviewLoaded(page: Page) {
  const preview = page.getByRole("img", { name: t("company.preview.alt") });
  await expect(preview).toBeVisible({ timeout: 10_000 });
  await expect
    .poll(() => preview.evaluate((image: HTMLImageElement) => image.naturalWidth))
    .toBe(576);
}

test.describe("US4 company data (feature 012)", () => {
  test("Admin fills in the company data, applies the logo, saves and sees it after a reload", async ({
    page,
  }) => {
    test.skip(
      test.info().project.name !== "phone",
      "one company record per E2E database: the phone project (360 px) runs the mutating flow",
    );
    // Two lines: the most the name allows.
    const name = `Kilian Testbetrieb\nInh. ${Math.random().toString(36).slice(2, 8)}`;
    const main = page.getByRole("main");

    await signInAs(page, "admin", "/admin");
    const tile = main.getByRole("link", { name: /^Firmendaten/ });
    await expect(tile).toBeVisible();
    // The tile line is the completeness: "Unvollständig" until name and address are saved.
    // The tile shows no line while the data load: wait for one of the two, or the state is read too early.
    const statuses = [t("company.status.complete"), t("company.status.incomplete")];
    await expect(tile).toContainText(new RegExp(`(?:${statuses.join("|")})$`));
    const incomplete = (await tile.innerText()).trim().endsWith(t("company.status.incomplete"));
    await tile.click();
    await expect(page.getByRole("heading", { level: 1, name: t("company.title") })).toBeVisible();

    const banner = page.getByText(t("company.incompleteBanner"));
    if (incomplete) await expect(banner).toBeVisible();
    else await expect(banner).toHaveCount(0);

    const field = (label: string) => page.getByRole("textbox", { name: label, exact: true });

    // Everything but the name, then an empty name: the error sits at the field and nothing is saved.
    await field(t("company.field.street")).fill("Teststraße 1");
    await field(t("company.field.postalCode")).fill("1010");
    await field(t("company.field.city")).fill("Wien");
    await field(t("company.field.country")).fill("Österreich");
    await field(t("company.field.vatId")).fill("ATU12345678");
    await field(t("company.field.phone")).fill("+43 1 2345678");
    await field(t("company.field.email")).fill("office@kilian.test");
    await field(t("company.field.website")).fill("https://kilian.test");
    await field(t("company.field.header")).fill("Danke für Ihren Einkauf");
    await field(t("company.field.footer")).fill("Auf Wiedersehen");

    await field(t("company.field.name")).fill("");
    await page.getByRole("button", { name: t("company.save") }).click();
    await expect(page.getByText(t("company.error.name.required"), { exact: true })).toBeVisible();
    await expect(field(t("company.field.name"))).toHaveAttribute("aria-invalid", "true");
    await expect(page.getByText(t("company.saved"), { exact: true })).toHaveCount(0);

    await field(t("company.field.name")).fill(name);

    // The logo: the file goes into the dialog, "Übernehmen" applies it, the dialog closes and the preview shows it.
    await page.getByRole("button", { name: t("company.logo.upload") }).click();
    const dialog = page.getByRole("dialog", { name: t("company.logo.dialog.title") });
    await dialog.locator('input[type="file"]').setInputFiles(LOGO_FILE);
    await dialog.getByRole("button", { name: t("company.logo.apply") }).click();
    await expect(dialog).toBeHidden();

    await expectPreviewLoaded(page);

    await page.getByRole("button", { name: t("company.save") }).click();
    await expect(page.getByText(t("company.saved"), { exact: true })).toBeVisible();

    // After a reload the data, the logo and the preview come from the server.
    await page.reload();
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(field(t("company.field.name"))).toHaveValue(name);
    await expect(field(t("company.field.vatId"))).toHaveValue("ATU12345678");
    await expect(field(t("company.field.header"))).toHaveValue("Danke für Ihren Einkauf");
    await expect(page.getByText(t("company.logo.present"))).toBeVisible();
    await expectPreviewLoaded(page);
    await expect(banner).toHaveCount(0);

    // The tile line is "Vollständig" now.
    await page.goto("/admin?as=admin");
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expect(
      page.getByRole("main").getByRole("link", { name: /^Firmendaten\s*Vollständig$/ }),
    ).toBeVisible();

    await page.goto("/admin/firmendaten?as=admin");
    await expect(page.getByText(t("loading"))).toHaveCount(0);
    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });

  test("A User sees no Firmendaten tile and gets the forbidden page at /admin/firmendaten", async ({
    page,
  }) => {
    await signInAs(page, "user", "/admin");
    await expect(page.getByRole("main").getByRole("link", { name: /^Firmendaten/ })).toHaveCount(0);

    await signInAs(page, "user", "/admin/firmendaten");
    await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
    await expect(page.getByText(t("error.forbidden.body"))).toBeVisible();

    await expectNoHorizontalOverflow(page);
    await expectNoAxeViolations(page);
  });
});
