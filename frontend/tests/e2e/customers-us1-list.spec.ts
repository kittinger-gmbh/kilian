import { expect, test, type Locator, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { validate } from "../../src/sections/articles/ean";
import { chooseSearchable } from "./searchableSelect";
import { ean13, expectNoAxeViolations, expectNoHorizontalOverflow } from "./posHelpers";
import { posViewports } from "./fixtures/customers";

// Quickstart journey 1 (US1, customers in a list), specs/015-customer-management, and T053.
// Runs against the container of CI job `image-e2e` (E2E mode, test-auth adapter) at 1280 px, 1024 px (touch) and 360 px, with
// axe checks. The database persists across runs: every run tags its customers (first name `Anna <tag>`) and uses a random PLZ and
// Ort, so the duplicate checks only see this run's rows; the list filter "mus" may show rows of earlier runs as well.

/** The path of a saved customer: the details page. */
const DETAILS = /\/kunden\/[0-9a-f-]{36}(\?.*)?$/;

async function signInAs(page: Page, path: string) {
  await page.goto(`${path}?as=admin`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** The text field of the customer form, by its label. */
function formField(
  page: Page,
  key: "firstName" | "lastName" | "street" | "houseNumber" | "plz" | "place" | "cardNumber",
): Locator {
  return page.getByRole("textbox", { name: t(`customers.form.${key}`), exact: true });
}

/** The level dropdown of the form (a SearchableSelect; its name carries the label "Rabattstufe"). */
function formLevel(page: Page): Locator {
  return page.getByRole("combobox", { name: /Rabattstufe/ });
}

function saveButton(page: Page): Locator {
  return page.getByRole("button", { name: t("customers.form.save"), exact: true });
}

/** The duplicate dialog of the form (a native dialog labelled by its title). */
function duplicateDialog(page: Page): Locator {
  return page.getByRole("dialog", { name: t("customers.duplicate.title") });
}

/**
 * The filter disclosure exists only on phones ("Filter" or "Filter (n)" button, `aria-expanded`); it is opened when closed.
 * On the desktop and tablet layouts there is no disclosure and this does nothing.
 */
async function openFilters(page: Page) {
  const toggle = page.locator("button[aria-expanded]").filter({ hasText: /^Filter/ });
  if ((await toggle.count()) === 0) return;
  if ((await toggle.getAttribute("aria-expanded")) === "false") await toggle.click();
}

/** The name filter: "Filter Name" in the table header, "Name" in the phone disclosure. */
function nameFilter(page: Page): Locator {
  return page.getByRole("textbox", { name: /^(Filter )?Name$/ });
}

/** The level filter: "Filter Rabattstufe" in the table header, "Rabattstufe" in the phone disclosure. */
function levelFilter(page: Page): Locator {
  return page.getByRole("combobox", { name: /Rabattstufe/ });
}

/** The card number of the details page, grouped as printed ("2147391 12345 6"); checked for the check digit. */
async function cardNumberOnDetails(page: Page): Promise<string> {
  const shown = page.locator("p").filter({ hasText: /^2147391 \d{5} \d$/ });
  await expect(shown).toHaveCount(1);
  const digits = ((await shown.textContent()) ?? "").replace(/\s/g, "");
  expect(validate(digits), `check digit of ${digits}`).toBe("valid");
  return digits;
}

/** Whether every row of the list is a "mus" name without a discount level (polled: the filter applies after a request). */
async function onlyMatchingRows(page: Page): Promise<boolean> {
  const rows = page.locator("tbody tr");
  const count = await rows.count();
  if (count === 0) return false;
  const levelLabel = t("customers.column.discountLevel");
  for (let index = 0; index < count; index++) {
    const row = rows.nth(index);
    const name = (await row.locator("td").first().allInnerTexts()).join(" ");
    const level = (await row.locator(`td[data-label="${levelLabel}"]`).allInnerTexts()).join(" ");
    if (!/mus/i.test(name) || level.trim() !== "") return false;
  }
  return true;
}

for (const [viewportName, config] of Object.entries(posViewports)) {
  test.describe(`US1 customers in a list at ${viewportName}`, () => {
    test.use(config);

    test("journey 1: numbers, checks, duplicates, address, filters and the way back", async ({
      page,
    }) => {
      const tag = Math.random().toString(36).slice(2, 8);
      // One random PLZ and Ort per run: the duplicate checks (name and place, address) only match this run's rows.
      const plz = String(1000 + Math.floor(Math.random() * 8000));
      const plzOther = String(1000 + Math.floor(Math.random() * 8000));
      const place = `Ort ${tag}`;
      const placeOther = `Ort ${tag} B`;
      const name = `Anna ${tag}`;
      const digits5 = String(10_000 + Math.floor(Math.random() * 89_999)).slice(0, 5);

      // 1. "Anna … Muster" without a card number: the details show a generated number with a valid check digit.
      await signInAs(page, "/kunden/neu");
      await formField(page, "firstName").fill(name);
      await formField(page, "lastName").fill("Muster");
      await formField(page, "street").fill("Hauptstr.");
      await formField(page, "houseNumber").fill("5");
      await formField(page, "plz").fill(plz);
      await formField(page, "place").fill(place);
      await chooseSearchable(formLevel(page), t("customers.level.none"));
      await saveButton(page).click();
      await expect(page).toHaveURL(DETAILS);
      const first = await cardNumberOnDetails(page);
      expect(first.startsWith("2147391")).toBe(true);

      // 2. A second customer with the same name in another place: its number is not the next integer.
      await signInAs(page, "/kunden/neu");
      await formField(page, "firstName").fill(name);
      await formField(page, "lastName").fill("Muster");
      await formField(page, "street").fill("Waldweg");
      await formField(page, "houseNumber").fill("2");
      await formField(page, "plz").fill(plzOther);
      await formField(page, "place").fill(placeOther);
      await chooseSearchable(formLevel(page), t("customers.level.none"));
      await saveButton(page).click();
      await expect(page).toHaveURL(DETAILS);
      const second = await cardNumberOnDetails(page);
      expect(Number(second)).not.toBe(Number(first) + 1);

      // 3. Card numbers typed by hand: a wrong check digit and an article EAN are refused in the form, nothing is saved.
      const valid = ean13(`2147391${digits5}`);
      const wrongCheck = valid.slice(0, 12) + String((Number(valid[12]) + 1) % 10);
      const articleEan = ean13(`2100000${digits5}`);
      await signInAs(page, "/kunden/neu");
      await formField(page, "firstName").fill(name);
      await formField(page, "lastName").fill("Muster");
      await formField(page, "street").fill("Nebenweg");
      await formField(page, "houseNumber").fill("1");
      await formField(page, "plz").fill("602");
      await formField(page, "place").fill(place);
      await formField(page, "cardNumber").fill(wrongCheck);
      await saveButton(page).click();
      await expect(
        page.getByText(t("customers.error.cardNumber.checkDigit"), { exact: true }),
      ).toBeVisible();
      await expect(page.getByText(t("customers.error.plz.format"), { exact: true })).toBeVisible();

      await formField(page, "cardNumber").fill(articleEan);
      await formField(page, "plz").fill("0123");
      await saveButton(page).click();
      await expect(
        page.getByText(t("customers.error.cardNumber.range"), { exact: true }),
      ).toBeVisible();
      await expect(page.getByText(t("customers.error.plz.format"), { exact: true })).toBeVisible();
      await expect(page).not.toHaveURL(DETAILS);

      // 4. The same name in the same PLZ and Ort: the duplicate dialog; "Trotzdem speichern" saves.
      await formField(page, "cardNumber").fill("");
      await formField(page, "plz").fill(plz);
      await chooseSearchable(formLevel(page), t("customers.level.none"));
      await saveButton(page).click();
      const dialog = duplicateDialog(page);
      await expect(dialog).toBeVisible();
      await expect(
        dialog.getByRole("heading", { name: t("customers.duplicate.byName") }),
      ).toBeVisible();
      await dialog
        .getByRole("button", { name: t("customers.duplicate.confirm"), exact: true })
        .click();
      await expect(page).toHaveURL(DETAILS);

      // 5. "Hauptstr. 5" next to "HAUPTSTRASSE 5" in the same PLZ and Ort: the address duplicate dialog.
      await signInAs(page, "/kunden/neu");
      await formField(page, "firstName").fill(`Dora ${tag}`);
      await formField(page, "lastName").fill("Test");
      await formField(page, "street").fill("HAUPTSTRASSE");
      await formField(page, "houseNumber").fill("5");
      await formField(page, "plz").fill(plz);
      await formField(page, "place").fill(place);
      await chooseSearchable(formLevel(page), t("customers.level.none"));
      await saveButton(page).click();
      await expect(
        duplicateDialog(page).getByRole("heading", { name: t("customers.duplicate.byAddress") }),
      ).toBeVisible();
      await duplicateDialog(page)
        .getByRole("button", { name: t("customers.duplicate.confirm"), exact: true })
        .click();
      await expect(page).toHaveURL(DETAILS);

      // 6. The list: the name filter "mus" and the level "Ohne Rabattstufe" show matching rows only.
      await signInAs(page, "/kunden");
      await openFilters(page);
      await nameFilter(page).fill("mus");
      await chooseSearchable(levelFilter(page), t("customers.filter.discountLevel.none"));
      await expect.poll(() => onlyMatchingRows(page)).toBe(true);
      await expectNoHorizontalOverflow(page);
      await expectNoAxeViolations(page);

      // 7. Open a customer and go back: the filters are still set, and the address holds no filter (only `page`).
      await page.locator("tbody tr").first().locator("a").first().click();
      await expect(page).toHaveURL(DETAILS);
      await page.getByRole("link", { name: t("common.back"), exact: true }).click();
      await expect(page).toHaveURL(/\/kunden(\?.*)?$/);
      await openFilters(page);
      await expect(nameFilter(page)).toHaveValue("mus");
      await expect(levelFilter(page)).toContainText(t("customers.filter.discountLevel.none"));
      const keys = [...new URL(page.url()).searchParams.keys()].filter((key) => key !== "as");
      expect(keys.filter((key) => key !== "page")).toEqual([]);
      await expectNoAxeViolations(page);
    });
  });
}
