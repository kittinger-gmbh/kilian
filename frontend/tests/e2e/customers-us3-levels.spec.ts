import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { t } from "../../src/i18n/de";
import {
  posViewports,
  seedCustomer,
  seedDiscountLevel,
  setDefaultDiscountLevel,
} from "./fixtures/customers";
import {
  ean13,
  expectNoAxeViolations,
  expectNoHorizontalOverflow,
  seedPosData,
} from "./posHelpers";

// Quickstart journeys 3 (discount levels, US3) and 4a (category flag, US3 scenario 6), specs/015-customer-management.
// Runs against the container of CI job `image-e2e` (E2E mode, test-auth adapter) at 360 px, 1024 px (touch) and 1280 px,
// with axe checks. Names carry a random tag: the database persists across runs.

type Headers = Record<string, string>;

/** Headers of a persona, for the API checks that a User is refused (`/test-auth/token`, as in `support/accounts.ts`). */
async function headersAs(request: APIRequestContext, persona: "admin" | "user"): Promise<Headers> {
  const token = (await (await request.get(`/test-auth/token?as=${persona}`)).json()) as {
    accessToken: string;
  };
  return { Authorization: `Bearer ${token.accessToken}` };
}

async function signInAs(page: Page, persona: string, path: string) {
  await page.goto(`${path}?as=${persona}`);
  await expect(page.getByText(t("loading"))).toHaveCount(0);
}

/** Creates a level in the dialog of the list (Admin); the dialog closes and the status bar confirms it. */
async function createLevelInUi(page: Page, name: string, percent: string) {
  await page.getByRole("button", { name: t("discountLevels.add") }).click();
  const dialog = page.getByRole("dialog", { name: t("discountLevels.form.addTitle") });
  await dialog.getByRole("textbox", { name: t("discountLevels.form.name") }).fill(name);
  await dialog.getByRole("textbox", { name: t("discountLevels.form.percent") }).fill(percent);
  await dialog.getByRole("button", { name: t("discountLevels.form.save") }).click();
  await expect(page.getByText(t("discountLevels.created", { name }))).toBeVisible();
}

/** A category with the seed's proceeds account; `parentId` makes it a subcategory. */
async function createCategory(
  request: APIRequestContext,
  headers: Headers,
  name: string,
  proceedsAccountId: string,
  parentId?: string,
): Promise<{ id: string; name: string }> {
  const response = await request.post("/api/categories", {
    headers,
    data: { name, proceedsAccountId, ...(parentId ? { parentId } : {}) },
  });
  expect(response.status(), `POST /api/categories ${name}`).toBe(201);
  return (await response.json()) as { id: string; name: string };
}

/** Admin ticks "Kein Kundenrabatt" in the edit dialog of the category's details page and saves. */
async function markCategoryInUi(page: Page, id: string, name: string) {
  await signInAs(page, "admin", `/admin/kategorien/${id}`);
  await page.getByRole("button", { name: t("categories.action.edit.label", { name }) }).click();
  const dialog = page.getByRole("dialog", { name: t("categories.form.editTitle") });
  await dialog.getByRole("checkbox", { name: t("categories.noCustomerDiscount") }).check();
  await dialog.getByRole("button", { name: t("categories.form.save") }).click();
  // The save is done when the status bar says so. The flag's text alone is also the checkbox of the dialog that is still open:
  // axe would then run while the message fades in, and measure a half-transparent colour. A message that is there is waited out.
  await expect(page.getByText(t("categories.saved", { name }))).toBeVisible();
  await expect(page.getByText(t("categories.noCustomerDiscount"), { exact: true })).toBeVisible();
  await expectNoAxeViolations(page);
}

// The default discount level is one mark for the whole database: the viewports run one after the other, so no other run moves it.
test.describe.serial("US3 discount levels and category flag", () => {
  for (const [viewportName, config] of Object.entries(posViewports)) {
    test.describe(`US3 discount levels and category flag at ${viewportName}`, () => {
      test.use(config);

      test("journey 3: two levels are created, one is set as default, and a User sees no Rabattstufen", async ({
        page,
        request,
      }) => {
        const tag = Math.random().toString(36).slice(2, 8);
        const standard = `E2E Stammkunde ${tag}`;
        const staff = `E2E Mitarbeiter ${tag}`;
        let standardId: string | undefined;

        try {
          // Admin creates both levels in the dialog of the list.
          await signInAs(page, "admin", "/admin/rabattstufen");
          await expect(
            page.getByRole("heading", { name: t("discountLevels.list.title") }),
          ).toBeVisible();
          await createLevelInUi(page, standard, "10");
          await createLevelInUi(page, staff, "20");
          await expect(page.getByRole("link", { name: standard })).toBeVisible();
          await expect(page.getByRole("link", { name: staff })).toBeVisible();
          await expectNoAxeViolations(page);
          await expectNoHorizontalOverflow(page);

          // Admin sets the first level as the default: a confirmation, then the badge in the list.
          await page.getByRole("link", { name: standard }).click();
          await page.getByRole("button", { name: t("discountLevels.action.setDefault") }).click();
          await page
            .getByRole("alertdialog", { name: t("discountLevels.setDefault.title") })
            .getByRole("button", { name: t("discountLevels.setDefault.confirm") })
            .click();
          await expect(
            page.getByText(t("discountLevels.defaultSet", { name: standard })),
          ).toBeVisible();
          standardId = new URL(page.url()).pathname.split("/").pop();
          await expectNoAxeViolations(page);

          await signInAs(page, "admin", "/admin/rabattstufen");
          const row = page.getByRole("row").filter({ hasText: standard });
          await expect(
            row.getByText(t("discountLevels.badge.default"), { exact: true }),
          ).toBeVisible();
          await expect(
            page
              .getByRole("row")
              .filter({ hasText: staff })
              .getByText(t("discountLevels.badge.default"), { exact: true }),
          ).toHaveCount(0);

          // A User has no entry point and gets the forbidden page on the list (the admin tiles hide it too).
          await signInAs(page, "user", "/admin/rabattstufen");
          await expect(
            page.getByRole("heading", { name: t("error.forbidden.title") }),
          ).toBeVisible();
          await expect(
            page.getByRole("heading", { name: t("discountLevels.list.title") }),
          ).toHaveCount(0);
          // The header's route title is the same word; the entry point is the link to the list.
          await expect(page.locator('a[href="/admin/rabattstufen"]')).toHaveCount(0);
          await expectNoAxeViolations(page);
        } finally {
          // The default mark is shared by the whole database: clear it again so other specs see no default.
          if (standardId) await setDefaultDiscountLevel(request, standardId, false);
        }
      });

      // The refusal of a used level needs a customer that uses it, seeded through POST /api/customers (US1, T045).
      test("journey 3: deleting a used level is refused with the number of customers", async ({
        page,
        request,
      }) => {
        const tag = Math.random().toString(36).slice(2, 8);
        const level = await seedDiscountLevel(request, tag, 10);
        await seedCustomer(request, tag, { discountLevelId: level.id });

        await signInAs(page, "admin", `/admin/rabattstufen/${level.id}`);
        await page
          .getByRole("button", {
            name: t("discountLevels.action.delete.label", { name: level.name }),
          })
          .click();
        await page
          .getByRole("alertdialog", { name: t("discountLevels.delete.title") })
          .getByRole("button", { name: t("discountLevels.delete.confirm") })
          .click();
        await expect(page.getByText(t("discountLevels.inUse", { count: 1 }))).toBeVisible();
        await expect(page.getByRole("heading", { name: level.name })).toBeVisible();
      });

      test("journey 4a: an Admin marks a category; an article of it and one of its subcategory get no customer discount", async ({
        page,
        request,
      }) => {
        const tag = Math.random().toString(36).slice(2, 8);
        const seed = await seedPosData(request, tag);
        const adminApi = seed.headers;

        // An article can only sit in a leaf category (a category with subcategories refuses it, `notLeaf`). So the two cases are
        // two categories: `marked` is a leaf with an article of its own; `parent` is marked and its subcategory `sub` holds an article.
        const marked = await createCategory(
          request,
          adminApi,
          `E2E Kein Rabatt ${tag}`,
          seed.proceedsAccountId,
        );
        const parent = await createCategory(
          request,
          adminApi,
          `E2E Kein Rabatt Ober ${tag}`,
          seed.proceedsAccountId,
        );
        const sub = await createCategory(
          request,
          adminApi,
          `E2E Unterkategorie ${tag}`,
          seed.proceedsAccountId,
          parent.id,
        );

        // One article per case, EAN-13 with a valid check digit (8 body digits, so the body never grows past 12 digits).
        const block = 10_000_000 + Math.floor(Math.random() * 80_000_000);
        const articleIn = async (categoryId: string, index: number) => {
          const ean = ean13(`4008${String(block + index)}`);
          const response = await request.post("/api/articles", {
            headers: adminApi,
            data: {
              name: `E2E Artikel ${tag} ${index}`,
              vendorId: seed.vendorId,
              categoryId,
              buyingPrice: 2.5,
              sellingPrice: 4.99,
              eans: [ean],
              generateCustomEan: false,
            },
          });
          expect(response.status(), "POST /api/articles").toBe(201);
          return ean;
        };
        const markedEan = await articleIn(marked.id, 0);
        const subEan = await articleIn(sub.id, 1);

        // Lookup as the till and the movement editors see it: an article of an unflagged category stays eligible.
        const eligibility = async (ean: string) => {
          const response = await request.get(`/api/articles/lookup?input=${ean}`, {
            headers: adminApi,
          });
          expect(response.status(), "GET /api/articles/lookup").toBe(200);
          const body = (await response.json()) as { match?: { customerDiscountEligible: boolean } };
          if (!body.match) throw new Error(`no lookup match for ${ean}`);
          return body.match.customerDiscountEligible;
        };
        expect(await eligibility(seed.articles[0]!.ean)).toBe(true);
        expect(await eligibility(markedEan)).toBe(true);
        expect(await eligibility(subEan)).toBe(true);

        // Admin marks the leaf category; the parent is marked too, and its subcategory shows the inherited flag.
        await markCategoryInUi(page, marked.id, marked.name);
        await markCategoryInUi(page, parent.id, parent.name);
        await signInAs(page, "admin", `/admin/kategorien/${sub.id}`);
        await expect(
          page.getByText(t("categories.noCustomerDiscount.inherited", { parent: parent.name }), {
            exact: true,
          }),
        ).toBeVisible();
        await expectNoAxeViolations(page);

        expect(await eligibility(markedEan)).toBe(false);
        expect(await eligibility(subEan)).toBe(false);
        // The till check (no customer default on the sale line) is asserted in the UI by US2 (customers-us2 journeys).
      });

      test("journey 4a: a User cannot change the Kein Kundenrabatt flag", async ({
        page,
        request,
      }) => {
        const tag = Math.random().toString(36).slice(2, 8);
        const seed = await seedPosData(request, tag);
        const adminApi = seed.headers;
        const categoryName = `E2E Flag Nutzer ${tag}`;
        const created = await request.post("/api/categories", {
          headers: adminApi,
          data: {
            name: categoryName,
            proceedsAccountId: seed.proceedsAccountId,
            noCustomerDiscount: true,
          },
        });
        expect(created.status(), "POST /api/categories").toBe(201);
        const category = (await created.json()) as { id: string };

        // The User gets the forbidden page for the category (route needs categories.manage) and no checkbox.
        await signInAs(page, "user", `/admin/kategorien/${category.id}`);
        await expect(page.getByRole("heading", { name: t("error.forbidden.title") })).toBeVisible();
        await expect(
          page.getByRole("checkbox", { name: t("categories.noCustomerDiscount") }),
        ).toHaveCount(0);
        await expectNoAxeViolations(page);

        // The API refuses a change of the flag as User; the flag stays set.
        const adminGet = await request.get(`/api/categories/${category.id}`, { headers: adminApi });
        const etag = adminGet.headers()["etag"];
        expect(etag, "ETag of the category").toBeTruthy();
        const userPut = await request.put(`/api/categories/${category.id}`, {
          headers: { ...(await headersAs(request, "user")), "If-Match": etag! },
          data: {
            name: categoryName,
            proceedsAccountId: seed.proceedsAccountId,
            noCustomerDiscount: false,
          },
        });
        expect(userPut.status(), "PUT /api/categories/{id} as User").toBe(403);
        const after = (await (
          await request.get(`/api/categories/${category.id}`, { headers: adminApi })
        ).json()) as { noCustomerDiscount: boolean };
        expect(after.noCustomerDiscount).toBe(true);
      });
    });
  }
});
