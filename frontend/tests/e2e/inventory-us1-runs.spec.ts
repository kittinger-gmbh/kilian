import AxeBuilder from "@axe-core/playwright";
import { expect, test, type APIRequestContext, type Page } from "@playwright/test";

import { chooseSearchable } from "./searchableSelect";

// Feature 007, US1 Independent Test: an Admin starts, closes, reopens and refuses duplicate inventory runs; a User sees
// only the open runs (spec US1). Runs against the E2E container with the test-auth adapter (research R15), once per
// project (phone 360x740, desktop 1280x800). The persona comes from `?as=admin|user`. The database persists across
// tests, so every location carries a per-run suffix; locations and runs are seeded through the API and removed again
// at the end. Runs are dated in the past (the day before yesterday) so they can be closed on the same day.
// The texts without a key yet are the binding German texts of contracts/ui-routes.md.

let suffix = newSuffix();
// Every test gets its own suffix: vendor, category, location and account names are unique in the database.
test.beforeEach(() => {
  suffix = newSuffix();
});

function newSuffix() {
  return `${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
}

/** `yyyy-MM-dd` of the day `days` days before today, in the browser's time zone. */
function isoDaysAgo(days: number): string {
  const date = new Date();
  date.setDate(date.getDate() - days);
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}`;
}

/** `yyyy-MM-dd` as `dd.MM.yyyy`. */
const deDate = (iso: string) => {
  const [year, month, day] = iso.split("-");
  return `${day}.${month}.${year}`;
};

const runName = (location: string, iso: string) => `Inventur ${location} zum ${deDate(iso)}`;

async function signInAs(page: Page, path: string, persona: "admin" | "user" = "admin") {
  await page.goto(`${path}${path.includes("?") ? "&" : "?"}as=${persona}`);
  await expect(page.getByText("Wird geladen …")).toHaveCount(0);
}

async function expectNoAxeViolations(page: Page) {
  // Wait for running animations (the status bar fades in) so axe never measures a half-transparent colour.
  // A transition that is reversed or cancelled (a hover that ends under the opening dialog) rejects `finished`; only the settling matters.
  await page.evaluate(async () => {
    while (document.getAnimations().length > 0) {
      await Promise.allSettled(document.getAnimations().map((a) => a.finished));
    }
  });
  const results = await new AxeBuilder({ page })
    .withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa", "wcag22aa"])
    .analyze();
  expect(results.violations).toEqual([]);
}

async function expectNoHorizontalScroll(page: Page) {
  const overflow = await page.evaluate(() =>
    Math.max(
      ...[document.documentElement, document.querySelector("main")].map((el) =>
        el ? el.scrollWidth - el.clientWidth : 0,
      ),
    ),
  );
  expect(overflow).toBeLessThanOrEqual(0);
}

/** Set-up and clean-up only, as Admin, through the API. */
async function adminHeaders(request: APIRequestContext) {
  const token = (await (await request.get("/test-auth/token?as=admin")).json()) as {
    accessToken: string;
  };
  return { Authorization: `Bearer ${token.accessToken}` };
}

async function create(
  request: APIRequestContext,
  headers: Record<string, string>,
  path: string,
  data: unknown,
) {
  const response = await request.post(path, { headers, data });
  expect(response.status(), path).toBe(201);
  return (await response.json()) as { id: string; etag: string };
}

/** Deletes a resource if it still exists; reads its current ETag first (If-Match). */
async function remove(request: APIRequestContext, headers: Record<string, string>, path: string) {
  const current = await request.get(path, { headers });
  const etag = current.headers()["etag"];
  if (!etag) return;
  await request.delete(path, { headers: { ...headers, "If-Match": etag } });
}

test.describe("Inventory US1: runs", () => {
  const seeded: { locationId: string; runIds: string[] }[] = [];
  const locationName = (label: string) => `Inventur ${label} ${suffix}`;

  test.afterAll(async ({ request }) => {
    const headers = await adminHeaders(request);
    for (const seed of seeded) {
      for (const runId of seed.runIds) {
        await remove(request, headers, `/api/inventory-runs/${runId}`);
      }
      await remove(request, headers, `/api/stock-locations/${seed.locationId}`);
    }
  });

  test("an Admin creates a run for the day before yesterday, closes, reopens it and is refused a duplicate", async ({
    page,
    request,
  }) => {
    const headers = await adminHeaders(request);
    const label = locationName("Laden");
    const location = await create(request, headers, "/api/stock-locations", { name: label });
    const seed = { locationId: location.id, runIds: [] as string[] };
    seeded.push(seed);
    const date = isoDaysAgo(2);
    const name = runName(label, date);

    await signInAs(page, "/inventur", "admin");
    await page.getByRole("button", { name: "Neue Inventur" }).click();
    const dialog = page.getByRole("dialog", { name: "Neue Inventur" });
    await expect(dialog).toBeVisible();
    await expectNoAxeViolations(page);
    await expectNoHorizontalScroll(page);
    await chooseSearchable(dialog.getByRole("combobox", { name: /Lagerort/ }), label);
    await dialog.getByLabel("Stichtag").fill(date);
    await dialog.getByRole("button", { name: "Anlegen" }).click();

    // The run is created and its capture page opens.
    await expect.poll(() => new URL(page.url()).pathname).toMatch(/^\/inventur\/[0-9a-f-]{36}$/);
    seed.runIds.push(new URL(page.url()).pathname.split("/")[2]!);

    await signInAs(page, "/inventur", "admin");
    const row = page.getByRole("row", { name: new RegExp(label) });
    await expect(row).toContainText(deDate(date));
    await expect(row).toContainText("Offen");
    await expectNoHorizontalScroll(page);

    // Close: the confirmation names the run; the row changes to Geschlossen.
    await page.getByRole("button", { name: `${name} schließen` }).click();
    const closeDialog = page.getByRole("alertdialog", { name: `${name} schließen?` });
    await expect(closeDialog).toBeVisible();
    await expectNoAxeViolations(page);
    await closeDialog.getByRole("button", { name: "Schließen", exact: true }).click();
    await expect(page.getByRole("status")).toContainText(`${name} geschlossen.`);
    await expect(page.getByRole("row", { name: new RegExp(label) })).toContainText("Geschlossen");

    // Reopen: the green confirmation; the row shows Offen again.
    await page.getByRole("button", { name: `${name} wieder öffnen` }).click();
    const reopenDialog = page.getByRole("alertdialog", { name: `${name} wieder öffnen?` });
    await expect(reopenDialog).toBeVisible();
    await reopenDialog.getByRole("button", { name: "Wieder öffnen", exact: true }).click();
    await expect(page.getByRole("status")).toContainText(`${name} wieder geöffnet.`);
    await expect(page.getByRole("row", { name: new RegExp(label) })).toContainText("Offen");

    // A second run for the same location and day is refused in the dialog.
    await page.getByRole("button", { name: "Neue Inventur" }).click();
    const again = page.getByRole("dialog", { name: "Neue Inventur" });
    await chooseSearchable(again.getByRole("combobox", { name: /Lagerort/ }), label);
    await again.getByLabel("Stichtag").fill(date);
    await again.getByRole("button", { name: "Anlegen" }).click();
    await expect(
      again.getByText(`Für „${label}“ gibt es bereits die Inventur zum ${deDate(date)}.`),
    ).toBeVisible();
    await expect(again).toBeVisible();
    await again.getByRole("button", { name: "Abbrechen" }).click();
    await expect(again).toBeHidden();

    await expectNoAxeViolations(page);
  });

  test("an Admin's run for today cannot be closed yet and can be created", async ({
    page,
    request,
  }) => {
    const headers = await adminHeaders(request);
    const label = locationName("Lager");
    const location = await create(request, headers, "/api/stock-locations", { name: label });
    const seed = { locationId: location.id, runIds: [] as string[] };
    seeded.push(seed);
    const today = isoDaysAgo(0);
    const name = runName(label, today);

    await signInAs(page, "/inventur", "admin");
    await page.getByRole("button", { name: "Neue Inventur" }).click();
    const dialog = page.getByRole("dialog", { name: "Neue Inventur" });
    await chooseSearchable(dialog.getByRole("combobox", { name: /Lagerort/ }), label);
    await dialog.getByLabel("Stichtag").fill(today);
    await dialog.getByRole("button", { name: "Anlegen" }).click();
    await expect.poll(() => new URL(page.url()).pathname).toMatch(/^\/inventur\/[0-9a-f-]{36}$/);
    seed.runIds.push(new URL(page.url()).pathname.split("/")[2]!);

    await signInAs(page, "/inventur", "admin");
    // Close is disabled on the Stichtag itself, with the hint naming the first closable day.
    const close = page.getByRole("button", { name: `${name} schließen` });
    await expect(close).toHaveAttribute("aria-disabled", "true");
    // Forced: Playwright would wait for an enabled button; the click must do nothing.
    await close.click({ force: true });
    await expect(page.getByRole("alertdialog")).toHaveCount(0);
    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });

  test("a User sees only the open runs and no management actions", async ({ page, request }) => {
    const headers = await adminHeaders(request);
    const openLabel = locationName("Hof");
    const closedLabel = locationName("Keller");
    const openLocation = await create(request, headers, "/api/stock-locations", {
      name: openLabel,
    });
    const closedLocation = await create(request, headers, "/api/stock-locations", {
      name: closedLabel,
    });
    const seed = { locationId: openLocation.id, runIds: [] as string[] };
    seeded.push(seed);
    const seedClosed = { locationId: closedLocation.id, runIds: [] as string[] };
    seeded.push(seedClosed);
    const date = isoDaysAgo(2);
    const open = await create(request, headers, "/api/inventory-runs", {
      locationId: openLocation.id,
      inventoryDate: date,
    });
    seed.runIds.push(open.id);
    const closed = await create(request, headers, "/api/inventory-runs", {
      locationId: closedLocation.id,
      inventoryDate: date,
    });
    seedClosed.runIds.push(closed.id);
    const closing = await request.post(`/api/inventory-runs/${closed.id}/close`, {
      headers: { ...headers, "If-Match": closed.etag },
    });
    expect(closing.status()).toBe(200);

    await signInAs(page, "/inventur", "user");
    await expect(page.getByRole("heading", { level: 1, name: "Inventur" })).toBeVisible();
    await expect(
      page.getByRole("link", { name: `${runName(openLabel, date)} öffnen` }),
    ).toHaveAttribute("href", `/inventur/${open.id}`);
    // The closed run is not listed, and there is no add button or close and reopen action.
    await expect(page.getByRole("row", { name: new RegExp(closedLabel) })).toHaveCount(0);
    await expect(page.getByRole("button", { name: "Neue Inventur" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: /schließen$/ })).toHaveCount(0);
    await expect(page.getByRole("button", { name: /wieder öffnen$/ })).toHaveCount(0);

    await expectNoHorizontalScroll(page);
    await expectNoAxeViolations(page);
  });
});
