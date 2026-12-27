import { expect, test, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import { formatEuro } from "../../src/lib/formatEuro";
import { chooseSearchable } from "./searchableSelect";
import { commissionArticle, commissionCategory, ean13, seedPosData } from "./posHelpers";

// Feature 017, US4 (quickstart journey 4): a sale of commission goods without a stored price is recorded in the movements
// with its count and "ohne Bestand"; the article has no stock, its EAN is refused in a delivery and in an Inventur, the sale
// can be cancelled, and the article cannot be deleted once it is sold. Sales use a normal 20 % proceeds account (selling on a
// Verrechnungskonto fails until US5). Everything is selected by the tag in its names.

const scanField = (page: Page) => page.getByRole("textbox", { name: t("pos.scan.label") });
const opener = (page: Page) =>
  page.getByRole("button", { name: t("pos.commission.title"), exact: true });

/** The money text as a regular expression: the no-break space of Intl matches any whitespace. */
const money = (value: number) => formatEuro(value).replace(/\u00a0/g, "\\s");

const LOOKUP = "Artikel suchen (EAN, Herstellerartikelnummer oder Name)";
const SCAN = "EAN scannen oder eingeben";

test.describe("Commission US4: stock, Inventur and deletion (journey 4)", () => {
  test("journey 4: three sales without stock, refusals in delivery and Inventur, cancellation, no delete", async ({
    page,
    request,
  }) => {
    const tag = Math.random().toString(36).slice(2, 8);
    const seed = await seedPosData(request, tag);
    const group = `Karten ${tag}`;
    const categoryId = await commissionCategory(
      request,
      seed.headers,
      seed.proceedsAccountId,
      group,
    );
    const name = `Karten, freier Preis ${tag}`;
    // The EAN is outside the numbers seedPosData takes for its articles (block + 0 and + 1).
    const ean = ean13(`4009${String((parseInt(tag, 36) % 400000) * 10 + 7).padStart(8, "0")}`);
    const articleId = await commissionArticle(request, seed.headers, {
      name,
      vendorId: seed.vendorId,
      categoryId,
      sellingPrice: null,
      ean,
    });
    const dialog = page.getByRole("dialog");
    const tile = () => dialog.getByRole("button", { name: new RegExp(`^${group}`) });
    const add = () => dialog.getByRole("button", { name: t("pos.commission.add", { name }) });

    // Sale: three units at 4,20 € (the same price merges into one line with the count 3).
    await page.goto(`/kassa/${seed.registerId}?as=user`);
    await expect(scanField(page)).toBeFocused();
    for (let unit = 0; unit < 3; unit++) {
      await opener(page).click();
      await tile().click();
      await add().click();
      const price = page.getByRole("dialog", { name: t("pos.price.title") });
      await price.getByRole("textbox", { name: t("pos.price.field") }).fill("4,20");
      await price.getByRole("button", { name: t("pos.price.apply"), exact: true }).click();
      await expect(price).toHaveCount(0);
    }
    await page.getByRole("button", { name: t("pos.action.pay") }).click();
    await page.getByRole("button", { name: t("pos.pay.exact") }).click();
    await page.getByRole("button", { name: t("pos.pay.finalize") }).click();
    await expect(
      page.getByText(new RegExp(`Verkauf \\d+ über ${money(12.6)} abgeschlossen\\.`)),
    ).toBeVisible();

    // The article has no stock: the API keeps stockTotal empty, and its page has no Bestand block.
    const read = await request.get(`/api/articles/${articleId}`, { headers: seed.headers });
    expect(read.status()).toBe(200);
    expect((await read.json()).stockTotal).toBeNull();

    // The article's page lists the sale with its count, and the movement says ohne Bestand.
    await page.goto(`/artikel/${articleId}?as=admin`);
    await expect(page.getByRole("heading", { level: 1, name })).toBeVisible();
    await expect(
      page.getByRole("heading", { level: 2, name: t("articles.details.stock") }),
    ).toHaveCount(0);
    await page.getByRole("button", { name: t("stock.movements.title") }).click();
    const saleRow = page.getByRole("row").filter({ hasText: "+3" });
    await expect(saleRow).toHaveCount(1);
    await saleRow.getByRole("link").click();
    await expect(page.getByRole("row", { name: new RegExp(name) })).toContainText(
      new RegExp(
        `${t("stock.lines.withoutStock")}\\s*·\\s*${t("stock.lines.countOf", { count: "3" })}`,
      ),
    );

    // Delivery: the EAN of the commission article is refused inline, nothing is added.
    await page.goto(`/start/lieferung?as=admin`);
    await chooseSearchable(
      page.getByRole("combobox", { name: "Lieferant" }),
      `E2E Lieferant ${tag}`,
    );
    await page.getByRole("checkbox", { name: `E2E Kassenlager ${tag}` }).check();
    const lookup = page.getByRole("textbox", { name: LOOKUP });
    await expect(lookup).toBeEnabled();
    await lookup.fill(ean);
    await lookup.press("Enter");
    await expect(
      page.getByText(t("stock.lookup.commission", { name }), { exact: true }),
    ).toBeVisible();

    // Inventur: a scan of the same EAN is refused with the error feedback and counts nothing.
    const today = new Date();
    const pad = (n: number) => String(n).padStart(2, "0");
    const inventoryDate = `${today.getFullYear()}-${pad(today.getMonth() + 1)}-${pad(today.getDate())}`;
    const run = await request.post("/api/inventory-runs", {
      headers: seed.headers,
      data: { locationId: seed.locationId, inventoryDate },
    });
    expect(run.status()).toBe(201);
    const runId = ((await run.json()) as { id: string }).id;
    await page.goto(`/inventur/${runId}?as=admin`);
    await page.getByRole("checkbox", { name: "Automatikmodus" }).check();
    const field = page.getByRole("textbox", { name: SCAN });
    await field.fill(ean);
    await field.press("Enter");
    await expect(
      page.getByText(t("inventory.refusal.commission", { name }), { exact: true }),
    ).toBeVisible();

    // Cancelling the sale records the cancellation with the negative count; the article still has no stock.
    await page.goto(`/kassa/${seed.registerId}/uebersicht?as=user`);
    await page.getByRole("button", { name: /^Belege/ }).click();
    await page.locator('a[href*="/buchungen/"]').first().click();
    await page.getByRole("button", { name: t("pos.cancel.action"), exact: true }).click();
    await page
      .getByRole("alertdialog", { name: /Verkauf \d+ stornieren\?/ })
      .getByRole("button", { name: t("pos.cancel.confirm"), exact: true })
      .click();
    await expect(page.getByText(t("pos.tx.cancelled"))).toBeVisible();

    await page.goto(`/artikel/${articleId}?as=admin`);
    await page.getByRole("button", { name: t("stock.movements.title") }).click();
    await expect(page.getByRole("row").filter({ hasText: "−3" })).toHaveCount(1);

    // Deleting the sold commission article is refused and points to deactivation.
    await page.goto(`/artikel?q=${encodeURIComponent(name)}&as=admin`);
    await page.getByRole("button", { name: t("articles.action.delete.label", { name }) }).click();
    await page
      .getByRole("alertdialog")
      .getByRole("button", { name: t("articles.delete.confirm") })
      .click();
    await expect(
      page.getByText(
        new RegExp(
          `„${name.replace(/[.*+?^${}()|[\]\\]/g, "\\$&")}“ hat .*kann nicht gelöscht werden`,
        ),
      ),
    ).toBeVisible();
  });
});
