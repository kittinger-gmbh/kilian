import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Articles (changed)" → "Erweiterte Suche"; tasks T062):
//   - fields "Bestand" (radio "Alle", "Mit Bestand", "Ohne Bestand") and "Lagerort" (select "Alle Lagerorte" and
//     all locations, deactivated marked; hint "Nur Artikel mit Bestand an diesem Lagerort.").
//   - result columns "Bestand" and, with a location, "Bestand {Lagerort}".

const ROUTE = "/artikelverwaltung/suche";
const DEKOWELT = "00000000-0000-0000-0000-0000000000a1";
const KERZEN = "00000000-0000-0000-0000-0000000000c2";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const ALTLAGER = "00000000-0000-0000-0000-0000000000e3";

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
const locations = [
  { id: REGAL, name: "Regal", isActive: true, etag: '"l1"' },
  { id: ALTLAGER, name: "Altlager", isActive: false, etag: '"l3"' },
];

const article = {
  id: "0195f6a0-0000-7000-8000-000000000001",
  articleNumber: 1001,
  name: "Stumpenkerze rot",
  vendor: { id: DEKOWELT, name: "Dekowelt", isActive: true },
  category: { id: KERZEN, displayName: "Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 9.9,
  isActive: true,
  stockTotal: 4,
  stockAtLocation: 2.5,
  etag: '"1"',
};

const fetchMock = vi.fn();
const base = "http://localhost";

function serve() {
  fetchMock.mockImplementation((url: string) => {
    const { pathname, searchParams } = new URL(url, base);
    if (pathname === "/api/vendors") return Promise.resolve(json(200, vendors));
    if (pathname === "/api/categories") return Promise.resolve(json(200, categories));
    if (pathname === "/api/stock-locations") return Promise.resolve(json(200, locations));
    if (pathname === "/api/articles") {
      // The one result carries the location figure only when the search names a location.
      const withLocation = searchParams.has("stockLocationId");
      const { stockAtLocation, ...plain } = article;
      return Promise.resolve(
        json(200, {
          items: [withLocation ? { ...article, stockAtLocation } : plain],
          page: 1,
          pageSize: 50,
          pageCount: 1,
          matchCount: 1,
          totalCount: 1,
        }),
      );
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const articleCalls = () =>
  fetchMock.mock.calls
    .map(([url]) => new URL(String(url), base))
    .filter((url) => url.pathname === "/api/articles")
    .map((url) => url.searchParams);

const locationSelect = () =>
  screen.getByRole("combobox", { name: "Lagerort" }) as HTMLSelectElement;

beforeEach(() => {
  setViewport(false);
  vi.stubGlobal("fetch", fetchMock);
  serve();
});
afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Advanced search: stock (US4)", () => {
  it("offers the stock radios and the location select with its hint; deactivated locations are marked", async () => {
    renderAt(ROUTE, viewer);
    await screen.findByRole("heading", { level: 1, name: "Erweiterte Suche" });

    const radios = within(screen.getByRole("radiogroup", { name: "Bestand" }));
    expect(
      radios.getAllByRole("radio").map((radio) => radio.parentElement?.textContent?.trim()),
    ).toEqual(["Alle", "Mit Bestand", "Ohne Bestand"]);
    expect(Array.from(locationSelect().options).map(text)).toEqual([
      "Alle Lagerorte",
      "Regal",
      "Altlager (deaktiviert)",
    ]);
    expect(screen.getByText("Nur Artikel mit Bestand an diesem Lagerort.")).toBeTruthy();
  });

  it("a search with a location sends stock and stockLocationId, and the result shows Bestand and Bestand {Lagerort}", async () => {
    renderAt(ROUTE, viewer);
    await screen.findByRole("heading", { level: 1, name: "Erweiterte Suche" });

    await userEvent.click(screen.getByRole("radio", { name: "Mit Bestand" }));
    await userEvent.selectOptions(locationSelect(), "Regal");
    await userEvent.click(screen.getByRole("button", { name: "Suchen" }));

    const table = await screen.findByRole("table", { name: "Suchergebnis" });
    const names = within(table).getAllByRole("columnheader").map(text);
    expect(names).toEqual(expect.arrayContaining(["Bestand", "Bestand Regal"]));
    const cells = within(table).getAllByRole("row")[1]!.querySelectorAll("td");
    expect(text(cells[names.indexOf("Bestand")]!)).toBe("4");
    expect(text(cells[names.indexOf("Bestand Regal")]!)).toBe("2,5");

    const last = articleCalls().at(-1)!;
    expect(last.get("stock")).toBe("inStock");
    expect(last.get("stockLocationId")).toBe(REGAL);
  });

  it("without a location the result has the total column only", async () => {
    renderAt(ROUTE, viewer);
    await screen.findByRole("heading", { level: 1, name: "Erweiterte Suche" });

    await userEvent.click(screen.getByRole("radio", { name: "Ohne Bestand" }));
    await userEvent.click(screen.getByRole("button", { name: "Suchen" }));

    const table = await screen.findByRole("table", { name: "Suchergebnis" });
    await waitFor(() => expect(within(table).getAllByRole("row")).toHaveLength(2));
    const names = within(table).getAllByRole("columnheader").map(text);
    expect(names).toContain("Bestand");
    expect(names.some((name) => name.startsWith("Bestand "))).toBe(false);
    expect(articleCalls().at(-1)!.get("stock")).toBe("noStock");
  });

  it("the search page has no axe violations", async () => {
    renderAt(ROUTE, viewer);
    await screen.findByRole("heading", { level: 1, name: "Erweiterte Suche" });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
