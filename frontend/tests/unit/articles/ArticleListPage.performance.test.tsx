import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt } from "../detailsTestUtils";

// Contract (ui-routes "Artikelliste", research R4): the list shows one page of 50 rows; paging is a
// request for the next page; the search is debounced by 300 ms, so a 10-character search sends exactly
// one request. Budgets are generous (jsdom is much slower than a browser), as in VendorsPage.performance.

const ROUTE = "/artikelverwaltung/artikel";
// 2000 ms: shared CI runners vary by about 2x in jsdom (steps measured between 470 and 1100 ms).
const BUDGET_MS = 2000;
const TOTAL = 120;
const PAGE_SIZE = 50;
const VENDOR = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";

const viewer: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "articles.edit",
  ] as CurrentUser["permissions"],
};

const vendors = [
  { id: VENDOR, name: "Dekowelt", calculationFactor: 2.5, isActive: true, etag: '"v1"' },
];
const categories = [
  {
    id: KERZEN,
    name: "Kerzen",
    displayName: "Kerzen",
    parentId: null,
    proceedsAccount: {
      id: "00000000-0000-0000-0000-0000000000b1",
      accountNumber: 4020,
      name: "Erlöse",
      isActive: true,
    },
    isActive: true,
    isLeaf: true,
    subcategoryCount: 0,
    activeArticleCount: 0,
    etag: '"c"',
  },
];

function makeArticles() {
  return Array.from({ length: TOTAL }, (_, index) => ({
    id: `0195f6a0-0000-7000-8000-${String(index + 1).padStart(12, "0")}`,
    name: `Artikel ${String(index + 1).padStart(3, "0")}`,
    vendor: { id: VENDOR, name: "Dekowelt", isActive: true },
    category: { id: KERZEN, displayName: "Kerzen", isActive: true },
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    isActive: true,
    etag: '"1"',
  }));
}

const articles = makeArticles();
const fetchMock = vi.fn();

/** `GET /api/articles` answers one page of the fixture; the search requests are recorded by the mock. */
function serve() {
  fetchMock.mockImplementation((url: string) => {
    const { pathname, searchParams } = new URL(url, "http://localhost");
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (pathname === "/api/articles") {
      const page = Number(searchParams.get("page") ?? 1);
      return Promise.resolve(
        json(200, {
          items: articles.slice((page - 1) * PAGE_SIZE, page * PAGE_SIZE),
          page,
          pageSize: PAGE_SIZE,
          pageCount: Math.ceil(TOTAL / PAGE_SIZE),
          matchCount: TOTAL,
          totalCount: TOTAL,
        }),
      );
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** Requests to the article list that carry the search term `q`. */
const searchRequests = () =>
  fetchMock.mock.calls
    .map(([url]) => new URL(String(url), "http://localhost"))
    .filter((url) => url.pathname === "/api/articles" && url.searchParams.has("q"));

const bodyRows = () => within(screen.getByRole("table")).getAllByRole("row").slice(2);

describe("ArticleListPage: performance (US3)", () => {
  beforeEach(() => {
    setViewport(false);
    document.body.innerHTML = "";
    vi.stubGlobal("fetch", fetchMock);
    serve();
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("renders a full page of 50 rows and switches pages within the time budget", async () => {
    const loadStart = performance.now();
    renderAt(ROUTE, viewer);
    await screen.findByRole("table");
    await waitFor(() => expect(bodyRows()).toHaveLength(PAGE_SIZE));
    const loadMs = performance.now() - loadStart;

    const pageStart = performance.now();
    const pagination = screen.getByRole("navigation", { name: "Seitennavigation" });
    await userEvent.click(within(pagination).getByRole("button", { name: "Weiter" }));
    await waitFor(() => expect(screen.getByText("Artikel 051")).toBeTruthy());
    const pageMs = performance.now() - pageStart;

    expect(bodyRows()).toHaveLength(PAGE_SIZE);
    console.info(`US3 frontend: load ${loadMs.toFixed(0)} ms, page switch ${pageMs.toFixed(0)} ms`);
    expect(loadMs).toBeLessThan(BUDGET_MS);
    expect(pageMs).toBeLessThan(BUDGET_MS);
  });

  it("has no axe violations with a full page of 50 rows", async () => {
    renderAt(ROUTE, viewer);
    await screen.findByRole("table");
    await waitFor(() => expect(bodyRows()).toHaveLength(PAGE_SIZE));
    expect((await axe(document.body)).violations).toEqual([]);
  });

  it("sends exactly one request for a 10-character search after the debounce", async () => {
    renderAt(ROUTE, viewer);
    const search = await screen.findByRole("searchbox", { name: "Artikel suchen" });
    await screen.findByRole("table");
    const before = fetchMock.mock.calls.length;

    await userEvent.type(search, "Stumpenker");
    await waitFor(() => expect(searchRequests()).toHaveLength(1), { timeout: 2000 });
    // Wait beyond the debounce window: no further request may follow.
    await new Promise((resolve) => setTimeout(resolve, 400));

    expect(searchRequests()).toHaveLength(1);
    expect(searchRequests()[0]!.searchParams.get("q")).toBe("Stumpenker");
    expect(fetchMock.mock.calls.length - before).toBe(1);
  });
});
