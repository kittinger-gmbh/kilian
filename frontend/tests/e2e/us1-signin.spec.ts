import { expect, test, type Page } from "@playwright/test";

// Runs against the container in environment E2E with the test-auth adapter (research R15).
// Texts are the German UI strings from src/i18n/de.ts.
const LOADING = "Wird geladen …";
const SESSION_EXPIRED = "Ihre Sitzung ist abgelaufen";

/** Desktop shows name and "Abmelden" directly; on the phone they sit at the bottom of the burger menu. */
async function openUserMenu(page: Page) {
  const signOut = page.getByRole("button", { name: "Abmelden" });
  const burger = page.getByRole("button", { name: "Menü öffnen" });
  await expect(signOut.or(burger)).toBeVisible();
  if (!(await signOut.isVisible())) {
    await burger.click();
  }
  await expect(signOut).toBeVisible();
}

async function expectSignedIn(page: Page, name: string) {
  await openUserMenu(page);
  await expect(page.getByText(`Angemeldet als ${name}`)).toBeVisible();
}

test.describe("US1 sign-in", () => {
  test("signed out shows only the loading text and no section content", async ({ page }) => {
    // Hold the token request so the sign-in never completes.
    await page.route("**/test-auth/token*", () => new Promise(() => {}));
    await page.goto("/");

    await expect(page.getByText(LOADING)).toBeVisible();
    await expect(page.locator("body")).toHaveText(LOADING);
    await expect(page.getByRole("heading")).toHaveCount(0);
    await expect(page.getByRole("navigation")).toHaveCount(0);
    await expect(page.getByRole("button")).toHaveCount(0);
  });

  test("signs in as admin and a deep link lands on the requested path", async ({ page }) => {
    const me = page.waitForResponse((r) => new URL(r.url()).pathname === "/api/me");
    await page.goto("/artikelverwaltung?as=admin");

    expect((await me).status()).toBe(200);
    await expect(page.getByText(LOADING)).toHaveCount(0);
    await expect.poll(() => new URL(page.url()).pathname).toBe("/artikelverwaltung/artikel");
  });

  test("shows the signed-in user and signs out again", async ({ page }) => {
    await page.goto("/start?as=admin");
    await expectSignedIn(page, "Test Admin");

    // The adapter signs in again on its own after sign-out; hold that to observe the signed-out state.
    await page.route("**/test-auth/token*", () => new Promise(() => {}));
    await page.getByRole("button", { name: "Abmelden" }).click();

    await expect(page.locator("body")).toHaveText(LOADING);
    await expect(page.getByText("Angemeldet als")).toHaveCount(0);
    await expect.poll(() => new URL(page.url()).pathname).toBe("/");
  });

  test("/api/me without a token is rejected with 401", async ({ page, request }) => {
    await page.goto("/start?as=admin");
    await expectSignedIn(page, "Test Admin");

    const fromPage = await page.evaluate(async () => (await fetch("/api/me")).status);
    expect(fromPage).toBe(401);
    expect((await request.get("/api/me")).status()).toBe(401);
  });

  test("an expired token mid-session shows the expiry notice and signs in again", async ({
    page,
  }) => {
    // Record whether the expiry text ever appears; it is replaced quickly by the redirect.
    await page.addInitScript((text) => {
      const observer = new MutationObserver(() => {
        if (document.body?.innerText.includes(text)) {
          window.sessionStorage.setItem("e2e.sawExpired", "1");
        }
      });
      document.addEventListener("DOMContentLoaded", () => {
        observer.observe(document.body, { childList: true, subtree: true, characterData: true });
      });
    }, SESSION_EXPIRED);

    await page.clock.install();
    await page.goto("/start?as=admin");
    await expectSignedIn(page, "Test Admin");

    // The next /api/me call is answered as an expired token; the one after that works.
    await page.route(
      "**/api/me",
      (route) =>
        route.fulfill({ status: 401, contentType: "application/problem+json", body: "{}" }),
      { times: 1 },
    );
    const reauthenticated = page.waitForResponse(
      (r) => new URL(r.url()).pathname === "/test-auth/token",
    );
    // Reload of /api/me is triggered by window focus after the 15 minute refresh interval.
    await page.clock.fastForward("16:00");
    await page.evaluate(() => window.dispatchEvent(new Event("focus")));

    await reauthenticated;
    await expect
      .poll(() => page.evaluate(() => window.sessionStorage.getItem("e2e.sawExpired")))
      .toBe("1");
    await expectSignedIn(page, "Test Admin");
  });
});
