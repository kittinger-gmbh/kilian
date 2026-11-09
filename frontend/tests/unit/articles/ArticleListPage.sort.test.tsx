import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/008-list-sorting/contracts/ui-routes.md): a sort button follows the filters Name, Lieferant, Kategorie,
// VK brutto (after "bis") and Bestand; it cycles ascending, descending, off; the request carries `sort` and `dir`; the active
// column header has `aria-sort`; the stacked phone filters show the buttons beside their fields.

const ROUTE = "/artikelverwaltung/artikel";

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

const article = (n: number) => ({
  id: `0195f6a0-0000-7000-8000-${String(n).padStart(12, "0")}`,
  name: `Kerze ${n}`,
  vendor: { id: "00000000-0000-0000-0000-0000000000a1", name: "Dekowelt", isActive: true },
  category: { id: "00000000-0000-0000-0000-0000000000c2", displayName: "Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 9.9,
  isActive: true,
  stockTotal: n,
  etag: '"1"',
});

const fetchMock = vi.fn();
const base = "http://localhost";

function serve() {
  fetchMock.mockImplementation((url: string) => {
    const { pathname } = new URL(url, base);
    if (pathname === "/api/vendors" || pathname === "/api/categories") {
      return Promise.resolve(json(200, []));
    }
    if (pathname === "/api/articles") {
      return Promise.resolve(
        json(200, {
          items: [article(1), article(2)],
          page: 1,
          pageSize: 50,
          pageCount: 1,
          matchCount: 2,
          totalCount: 2,
        }),
      );
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

/** The query of the latest article list request. */
function lastQuery() {
  const calls = fetchMock.mock.calls
    .map(([url]) => new URL(url as string, base))
    .filter((url) => url.pathname === "/api/articles");
  return calls[calls.length - 1]!.searchParams;
}

const sortButton = (column: string) =>
  screen.getByRole("button", {
    name: new RegExp(
      `^(Nach ${column} (auf|ab)steigend sortieren|Sortierung nach ${column} aufheben)$`,
    ),
  });

async function ready() {
  await screen.findByRole("heading", { level: 1, name: "Artikelliste" });
  await waitFor(() =>
    expect(within(screen.getByRole("table")).getAllByRole("row")).toHaveLength(4),
  );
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

describe("Article list: sorting (feature 008)", () => {
  it("has a sort button beside each filter and none for the other columns", async () => {
    renderAt(ROUTE, viewer);
    await ready();

    for (const column of ["Name", "Lieferant", "Kategorie", "VK brutto", "Bestand"]) {
      expect(sortButton(column)).toBeTruthy();
    }
    expect(screen.getAllByRole("button", { name: /sortier/i })).toHaveLength(5);
  });

  it("puts each button on the same line as its filter, after the control", async () => {
    renderAt(ROUTE, viewer);
    await ready();

    const vendorFilter = screen.getByRole("combobox", { name: /^Filter Lieferant/ });
    expect(vendorFilter.closest("td")?.contains(sortButton("Lieferant"))).toBe(true);
    // The price range is one field with its own sort button beside it.
    const price = screen.getByRole("button", { name: /^Filter VK/ });
    expect(price.closest("td")?.contains(sortButton("VK brutto"))).toBe(true);
    expect(sortButton("VK brutto").parentElement?.contains(price)).toBe(true);
  });

  it("cycles ascending, descending, off and sends sort and dir", async () => {
    const user = userEvent.setup();
    const router = renderAt(ROUTE, viewer);
    await ready();

    await user.click(sortButton("VK brutto"));
    await waitFor(() => expect(lastQuery().get("sort")).toBe("sellingPrice"));
    expect(lastQuery().get("dir")).toBe("asc");
    expect(router.state.location.search).toContain("sort=sellingPrice");

    await user.click(sortButton("VK brutto"));
    await waitFor(() => expect(lastQuery().get("dir")).toBe("desc"));
    expect(router.state.location.search).toContain("dir=desc");

    await user.click(sortButton("VK brutto"));
    await waitFor(() => expect(lastQuery().has("sort")).toBe(false));
    expect(router.state.location.search).not.toContain("sort=");
  });

  it("replaces the sort of another column and marks the active header", async () => {
    const user = userEvent.setup();
    renderAt(ROUTE, viewer);
    await ready();

    await user.click(sortButton("Lieferant"));
    await waitFor(() => expect(lastQuery().get("sort")).toBe("vendor"));
    await user.click(sortButton("Kategorie"));
    await waitFor(() => expect(lastQuery().get("sort")).toBe("category"));
    expect(lastQuery().get("dir")).toBe("asc");

    const headers = within(screen.getByRole("table")).getAllByRole("columnheader");
    const sorted = headers.filter((header) => header.getAttribute("aria-sort"));
    expect(sorted.map(text)).toEqual(["Kategorie"]);
    expect(sorted[0]!.getAttribute("aria-sort")).toBe("ascending");
  });

  it("keeps the count line and the filters when the sort changes", async () => {
    const user = userEvent.setup();
    const router = renderAt(`${ROUTE}?stock=inStock&page=1`, viewer);
    await ready();
    const count = () => text(document.querySelector('p[tabindex="-1"]')!);
    const before = count();

    await user.click(sortButton("Bestand"));
    await waitFor(() => expect(lastQuery().get("sort")).toBe("stock"));

    expect(lastQuery().get("stock")).toBe("inStock");
    expect(router.state.location.search).toContain("stock=inStock");
    expect(count()).toBe(before);
  });

  it("restores the sort from the address", async () => {
    renderAt(`${ROUTE}?sort=name&dir=desc`, viewer);
    await ready();

    expect(lastQuery().get("sort")).toBe("name");
    expect(lastQuery().get("dir")).toBe("desc");
    expect(screen.getByRole("button", { name: "Sortierung nach Name aufheben" })).toBeTruthy();
  });

  it("ignores an unknown sort in the address", async () => {
    renderAt(`${ROUTE}?sort=nope&dir=up`, viewer);
    await ready();

    expect(lastQuery().has("sort")).toBe(false);
  });

  it("announces the new sort once the list has reloaded", async () => {
    const user = userEvent.setup();
    renderAt(ROUTE, viewer);
    await ready();

    await user.click(sortButton("Lieferant"));
    await screen.findByText("Sortiert nach Lieferant, aufsteigend.");
    await user.click(sortButton("Lieferant"));
    await screen.findByText("Sortiert nach Lieferant, absteigend.");
    await user.click(sortButton("Lieferant"));
    await screen.findByText("Sortierung aufgehoben.");
  });

  it("shows the buttons beside their fields in the stacked phone filters", async () => {
    setViewport(true);
    const user = userEvent.setup();
    renderAt(ROUTE, viewer);
    await screen.findByRole("heading", { level: 1, name: "Artikelliste" });

    await user.click(await screen.findByRole("button", { name: /^Filter/ }));
    for (const column of ["Name", "Lieferant", "Kategorie", "VK brutto", "Bestand"]) {
      expect(sortButton(column)).toBeTruthy();
    }
    // Each button shares its row with the control, the label stays above.
    const vendorLabel = screen.getByText("Lieferant", { selector: "label" });
    expect(vendorLabel.parentElement?.contains(sortButton("Lieferant"))).toBe(true);
    expect(vendorLabel.nextElementSibling?.contains(sortButton("Lieferant"))).toBe(true);
  });
});
