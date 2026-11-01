import { MemoryRouter } from "react-router";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import VendorsPage from "../../../src/sections/admin/vendors/VendorsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// SC-005: with 500 vendors the list renders and the "Deaktivierte anzeigen" toggle takes effect
// without a further request and well within a generous budget (jsdom is much slower than a browser).

// 2000 ms: shared CI runners vary by about 2x in jsdom (steps measured between 470 and 1100 ms).
const BUDGET_MS = 2000;
const TOTAL = 500;
const INACTIVE = 100;

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

const fetchMock = vi.fn();

function makeVendors() {
  return Array.from({ length: TOTAL }, (_, i) => ({
    id: `id-${i}`,
    name: `Lieferant ${String(i).padStart(3, "0")}`,
    calculationFactor: 2.5,
    activeArticleCount: 0,
    isActive: i >= INACTIVE,
    etag: `"id-${i}-v1"`,
  }));
}

function renderPage() {
  const client = {
    acquireTokenSilent: vi.fn().mockResolvedValue({ accessToken: "tok" }),
    loginRedirect: vi.fn(),
  } as unknown as AuthClient;
  return render(
    <AuthContext.Provider value={{ client, account, scopes: [], onSessionExpired: () => {} }}>
      <SessionContext.Provider value={{ user, reload: async () => {} }}>
        <MemoryRouter>
          <VendorsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

describe("VendorsPage: performance with 500 vendors (SC-005)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation((url: string) =>
      Promise.resolve(
        url === "/api/vendors"
          ? new Response(JSON.stringify(makeVendors()), {
              status: 200,
              headers: { "Content-Type": "application/json" },
            })
          : new Response(null, { status: 404 }),
      ),
    );
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("renders the list and applies the toggle without a request within the time budget", async () => {
    const loadStart = performance.now();
    renderPage();
    const box = await screen.findByRole("switch", { name: t("vendors.showInactive") });
    await screen.findByRole("table");
    const loadMs = performance.now() - loadStart;

    expect(screen.getAllByRole("row")).toHaveLength(1 + TOTAL - INACTIVE);
    const requests = fetchMock.mock.calls.length;

    const toggleStart = performance.now();
    await userEvent.click(box);
    const toggleMs = performance.now() - toggleStart;

    expect(screen.getAllByRole("row")).toHaveLength(1 + TOTAL);
    expect(screen.getByText("Lieferant 000")).toBeTruthy();
    expect(fetchMock.mock.calls).toHaveLength(requests);
    console.info(`SC-005 frontend: load ${loadMs.toFixed(0)} ms, toggle ${toggleMs.toFixed(0)} ms`);
    expect(toggleMs).toBeLessThan(BUDGET_MS);
  });
});
