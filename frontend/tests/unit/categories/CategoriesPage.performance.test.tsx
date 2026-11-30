import { MemoryRouter } from "react-router";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import type { AccountInfo } from "@azure/msal-browser";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { AuthContext } from "../../../src/auth/authContext";
import type { AuthClient } from "../../../src/auth/authClient";
import { t } from "../../../src/i18n/de";
import CategoriesPage from "../../../src/sections/admin/categories/CategoriesPage";
import { SessionContext, type CurrentUser } from "../../../src/session/sessionContext";
import { allPermissions, setViewport } from "../shellTestUtils";

// SC-007: with 500 categories (50 parents with 9 subcategories each) the tree renders and the
// "Deaktivierte anzeigen" switch, "Alle einklappen", "Alle ausklappen" and the search take effect
// without a further request and well within a generous budget (jsdom is much slower than a browser).

// 2000 ms: shared CI runners vary by about 2x in jsdom (steps measured between 470 and 1100 ms).
const BUDGET_MS = 2000;
const PARENTS = 50;
const CHILDREN = 9;
const TOTAL = PARENTS * (1 + CHILDREN);
const INACTIVE_PARENTS = 10;
const INACTIVE = INACTIVE_PARENTS * (1 + CHILDREN);

const account = { homeAccountId: "h", localAccountId: "l", name: "Erika Muster" } as AccountInfo;
const user: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

const proceedsAccount = {
  id: "acc-1",
  accountNumber: 4020,
  kind: "proceeds",
  name: "Erlöse 20 %",
  isActive: true,
};
const fetchMock = vi.fn();

function makeCategories() {
  const list = [];
  for (let p = 0; p < PARENTS; p++) {
    const parentName = `Eltern ${String(p).padStart(2, "0")}`;
    const isActive = p >= INACTIVE_PARENTS;
    list.push({
      id: `p-${p}`,
      name: parentName,
      displayName: parentName,
      parentId: null,
      proceedsAccount,
      isActive,
      isLeaf: false,
      subcategoryCount: CHILDREN,
      activeArticleCount: 0,
      etag: `"p-${p}-v1"`,
    });
    for (let c = 0; c < CHILDREN; c++) {
      const name = `Kind ${p}-${c}`;
      list.push({
        id: `c-${p}-${c}`,
        name,
        displayName: `${parentName} | ${name}`,
        parentId: `p-${p}`,
        proceedsAccount,
        isActive,
        isLeaf: true,
        subcategoryCount: 0,
        activeArticleCount: 0,
        etag: `"c-${p}-${c}-v1"`,
      });
    }
  }
  return list;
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
          <CategoriesPage />
        </MemoryRouter>
      </SessionContext.Provider>
    </AuthContext.Provider>,
  );
}

describe("CategoriesPage: performance with 500 categories (SC-007)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    fetchMock.mockImplementation((url: string) =>
      Promise.resolve(
        url === "/api/categories"
          ? new Response(JSON.stringify(makeCategories()), {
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

  it("renders the tree and applies switch, collapse, expand and search without a request within the time budget", async () => {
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

    const collapseStart = performance.now();
    await userEvent.click(screen.getByRole("button", { name: t("categories.collapseAll") }));
    const collapseMs = performance.now() - collapseStart;
    expect(screen.getAllByRole("row")).toHaveLength(1 + PARENTS);

    const expandStart = performance.now();
    await userEvent.click(screen.getByRole("button", { name: t("categories.expandAll") }));
    const expandMs = performance.now() - expandStart;
    expect(screen.getAllByRole("row")).toHaveLength(1 + TOTAL);

    const searchStart = performance.now();
    await userEvent.type(
      screen.getByRole("searchbox", { name: t("categories.search.label") }),
      "Kind 7-3",
    );
    const searchMs = performance.now() - searchStart;
    expect(screen.getAllByRole("row").length).toBeLessThan(1 + TOTAL);
    expect(screen.getByText("Kind 7-3")).toBeTruthy();

    expect(fetchMock.mock.calls).toHaveLength(requests);
    console.info(
      `SC-007 categories: load ${loadMs.toFixed(0)} ms, switch ${switchMs.toFixed(0)} ms, collapse ${collapseMs.toFixed(0)} ms, expand ${expandMs.toFixed(0)} ms, search ${searchMs.toFixed(0)} ms`,
    );
    for (const ms of [switchMs, collapseMs, expandMs, searchMs]) {
      expect(ms).toBeLessThan(BUDGET_MS);
    }
    // The per-step budget above is the assertion; the test timeout only has to survive a loaded CI runner.
  }, 30_000);
});
