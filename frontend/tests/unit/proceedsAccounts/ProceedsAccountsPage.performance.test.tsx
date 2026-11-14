import { MemoryRouter } from "react-router";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import ProceedsAccountsPage from "../../../src/sections/admin/proceedsAccounts/ProceedsAccountsPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// SC-007: with 200 proceeds accounts the list renders and the "Deaktivierte anzeigen" switch and the
// search take effect without a further request and well within a generous budget (jsdom is much
// slower than a browser).

// 2000 ms: shared CI runners vary by about 2x in jsdom (steps measured between 470 and 1100 ms).
const BUDGET_MS = 2000;
const TOTAL = 200;
const INACTIVE = 40;

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

const fetchMock = vi.fn();

function makeAccounts() {
  return Array.from({ length: TOTAL }, (_, i) => ({
    id: `id-${i}`,
    accountNumber: 4000 + i,
    kind: "proceeds",
    name: `Erlöse ${String(i).padStart(3, "0")}`,
    taxRate: { id: "rate-1", percentage: 20, isActive: true },
    isActive: i >= INACTIVE,
    categoryCount: 0,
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
          <ProceedsAccountsPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

describe("ProceedsAccountsPage: performance with 200 accounts (SC-007)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation((url: string) =>
      Promise.resolve(
        url === "/api/proceeds-accounts"
          ? new Response(JSON.stringify(makeAccounts()), {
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

  it("renders the list and applies switch and search without a request within the time budget", async () => {
    const loadStart = performance.now();
    renderPage();
    const box = await screen.findByRole("switch", { name: t("common.showInactive") });
    await screen.findByRole("table");
    const loadMs = performance.now() - loadStart;

    expect(screen.getAllByRole("row")).toHaveLength(1 + TOTAL - INACTIVE);
    const requests = fetchMock.mock.calls.length;

    const switchStart = performance.now();
    await userEvent.click(box);
    const switchMs = performance.now() - switchStart;
    expect(screen.getAllByRole("row")).toHaveLength(1 + TOTAL);

    const searchStart = performance.now();
    await userEvent.type(
      screen.getByRole("searchbox", { name: t("proceedsAccounts.search.label") }),
      "Erlöse 15",
    );
    const searchMs = performance.now() - searchStart;
    expect(screen.getAllByRole("row")).toHaveLength(1 + 10);

    expect(fetchMock.mock.calls).toHaveLength(requests);
    console.info(
      `SC-007 proceeds accounts: load ${loadMs.toFixed(0)} ms, switch ${switchMs.toFixed(0)} ms, search ${searchMs.toFixed(0)} ms`,
    );
    expect(switchMs).toBeLessThan(BUDGET_MS);
    expect(searchMs).toBeLessThan(BUDGET_MS);
  });
});
