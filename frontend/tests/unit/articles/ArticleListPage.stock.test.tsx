import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";
import { chooseOption, optionTextsOf } from "../selectHelpers";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Articles (changed)"; tasks T062):
//   - column "Bestand" (quantity format, right-aligned) before "Aktionen".
//   - quick filter "Bestand" (select: "Alle", "Mit Bestand", "Ohne Bestand", "Negativer Bestand") writes
//     `stock=inStock|noStock|negative`; it is reset by "Filter zurücksetzen" and starts again on page 1.
//   - "Negativer Bestand" lists the articles whose total stock is below 0 (007, research R16, tasks T062).

const ROUTE = "/artikelverwaltung/artikel";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";

const viewer: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};

const vendors = [
  {
    id: DEKOWELT,
    name: "Dekowelt",
    calculationFactor: 2.5,
    isActive: true,
    activeArticleCount: 0,
    etag: '"v1"',
  },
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
    etag: '"c1"',
  },
];

/** Three articles: stock 2,5 · none · 12,125. */
const rows = [
  stocked(1, "Stumpenkerze eins", 2.5),
  stocked(2, "Stumpenkerze zwei", 0),
  stocked(3, "Stumpenkerze drei", 12.125),
];

/** The only article with a negative total stock (listed by "Negativer Bestand"). */
const negativeRow = stocked(4, "Kerzenhalter minus", -1);

function stocked(n: number, name: string, stockTotal: number) {
  return {
    id: `0195f6a0-0000-7000-8000-${String(n).padStart(12, "0")}`,
    name,
    vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
    category: { id: KERZEN, displayName: "Kerzen", isActive: true },
    buyingPrice: 3.98,
    sellingPrice: 9.9,
    isActive: true,
    stockTotal,
    etag: '"1"',
  };
}

const fetchMock = vi.fn();
const base = "http://localhost";

/** `GET /api/articles` as the server answers: the stock criterion filters, paging is clamped to the last page. */
function serveArticles(params: URLSearchParams) {
  const stock = params.get("stock");
  const pool = stock === "negative" ? [negativeRow] : rows;
  const matches = pool.filter((row) =>
    stock === "inStock" ? row.stockTotal > 0 : stock === "noStock" ? row.stockTotal === 0 : true,
  );
  return json(200, {
    items: matches,
    page: 1,
    pageSize: 50,
    pageCount: 1,
    matchCount: matches.length,
    totalCount: rows.length,
  });
}

function serve() {
  fetchMock.mockImplementation((url: string) => {
    const { pathname, searchParams } = new URL(url, base);
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (pathname === "/api/articles") return Promise.resolve(serveArticles(searchParams));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const stockSelect = () => screen.getByRole("combobox", { name: /^Filter Bestand/ });
const bodyRows = () => within(screen.getByRole("table")).getAllByRole("row").slice(2);
const headers = () => within(screen.getByRole("table")).getAllByRole("columnheader").map(text);

async function ready() {
  await screen.findByRole("heading", { level: 1, name: "Artikelliste" });
  await waitFor(() => expect(bodyRows()).toHaveLength(3));
}

beforeEach(() => {
  setViewport(false);
  vi.stubGlobal("fetch", fetchMock);
  serve();
});
afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Article list: stock (US4)", () => {
  it("shows the stock column in quantity format, before the actions column", async () => {
    renderAt(ROUTE, viewer);
    await ready();

    const names = headers();
    expect(names.indexOf("Bestand")).toBeGreaterThan(-1);
    expect(names.indexOf("Bestand")).toBeLessThan(names.indexOf("Aktionen"));
    expect(
      bodyRows().map((row) => text(row.querySelectorAll("td")[names.indexOf("Bestand")]!)),
    ).toEqual(["2,5", "0", "12,125"]);
  });

  it("the quick filter offers Alle, Mit Bestand, Ohne Bestand and Negativer Bestand and writes the criterion to the address", async () => {
    const router = renderAt(ROUTE, viewer);
    await ready();

    expect(await optionTextsOf(stockSelect())).toEqual([
      "Alle",
      "Mit Bestand",
      "Ohne Bestand",
      "Negativer Bestand",
    ]);

    await chooseOption(stockSelect(), "Mit Bestand");
    await waitFor(() => expect(bodyRows()).toHaveLength(2));
    expect(router.state.location.search).toContain("stock=inStock");

    await chooseOption(stockSelect(), "Ohne Bestand");
    await waitFor(() => expect(bodyRows()).toHaveLength(1));
    expect(router.state.location.search).toContain("stock=noStock");

    await chooseOption(stockSelect(), "Alle");
    await waitFor(() => expect(bodyRows()).toHaveLength(3));
    expect(router.state.location.search).not.toContain("stock=");
  });

  it("Negativer Bestand writes stock=negative to the address and lists only the negative articles", async () => {
    const router = renderAt(ROUTE, viewer);
    await ready();

    await chooseOption(stockSelect(), "Negativer Bestand");

    await waitFor(() => expect(bodyRows()).toHaveLength(1));
    expect(router.state.location.search).toContain("stock=negative");
    expect(text(bodyRows()[0]!)).toContain("Kerzenhalter minus");
    expect(text(bodyRows()[0]!)).toContain("−1");
  });

  it("Filter zurücksetzen clears Negativer Bestand", async () => {
    const router = renderAt(ROUTE, viewer);
    await ready();
    await chooseOption(stockSelect(), "Negativer Bestand");
    await waitFor(() => expect(bodyRows()).toHaveLength(1));

    await userEvent.click(screen.getByRole("button", { name: "Filter zurücksetzen" }));

    await waitFor(() => expect(bodyRows()).toHaveLength(3));
    expect(stockSelect().textContent).toBe("Alle");
    expect(router.state.location.search).not.toContain("stock=");
  });

  it("a change of the stock filter starts on the first page", async () => {
    const router = renderAt(`${ROUTE}?page=2`, viewer);
    await ready();

    await chooseOption(stockSelect(), "Mit Bestand");

    await waitFor(() => expect(router.state.location.search).toContain("stock=inStock"));
    expect(router.state.location.search).not.toContain("page=");
  });

  it("Filter zurücksetzen clears the stock filter", async () => {
    const router = renderAt(ROUTE, viewer);
    await ready();
    await chooseOption(stockSelect(), "Mit Bestand");
    await waitFor(() => expect(bodyRows()).toHaveLength(2));

    await userEvent.click(screen.getByRole("button", { name: "Filter zurücksetzen" }));

    await waitFor(() => expect(bodyRows()).toHaveLength(3));
    expect(stockSelect().textContent).toBe("Alle");
    expect(router.state.location.search).not.toContain("stock=");
  });

  it("the list with the stock column has no axe violations", async () => {
    renderAt(ROUTE, viewer);
    await ready();

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
