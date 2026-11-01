import { expect, type Locator } from "@playwright/test";

/**
 * Picks an option by its text in a `SearchableSelect`: opens the popup, types into the search box (the
 * options may still be loading, the search narrows the list) and clicks the exact option. The "Alle …" entry is
 * listed only while the search is empty, so it is clicked without typing.
 */
export async function chooseSearchable(select: Locator, label: string): Promise<void> {
  await select.click();
  const page = select.page();
  if (!label.startsWith("Alle ")) await page.keyboard.type(label);
  const option = page.getByRole("option", { name: label, exact: true });
  await expect(option).toBeVisible();
  await option.click();
  await expect(select).toContainText(label);
}
