import { screen, within } from "@testing-library/react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { at, json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Articles (changed)" → "Article details"; tasks T062):
//   - section h2 "Bestand" after the data block: table "Lagerort" / "Menge" (right), footer "Gesamt";
//     deactivated locations are marked "(deaktiviert)"; without stock "Kein Bestand.".

const id = "0195f6a0-0000-7000-8000-000000000001";
const vendorId = "00000000-0000-0000-0000-0000000000a1";
const categoryId = "00000000-0000-0000-0000-0000000000c2";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const ALTLAGER = "00000000-0000-0000-0000-0000000000e3";

const base = {
  id,
  articleNumber: 1042,
  name: "Stumpenkerze rot",
  vendor: { id: vendorId, name: "Dekowelt", isActive: true },
  category: { id: categoryId, displayName: "Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  isActive: true,
  stockTotal: 3.5,
  eans: [],
  etag: '"2"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
  stock: {
    total: 3.5,
    locations: [
      { location: { id: REGAL, name: "Regal", isActive: true }, quantity: 2.5 },
      { location: { id: ALTLAGER, name: "Altlager", isActive: false }, quantity: 1 },
    ],
  },
};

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

const fetchMock = vi.fn();
const path = `/artikelverwaltung/artikel/${id}`;

function serve(article: unknown) {
  fetchMock.mockImplementation((url: string) => {
    if (url === `/api/articles/${id}`) return Promise.resolve(json(200, article, { ETag: '"2"' }));
    if (url === `/api/articles/${id}/history`) return Promise.resolve(json(200, []));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

beforeEach(() => {
  setViewport(false);
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Article details: stock (US4)", () => {
  it("shows the stock per location with the total, deactivated locations marked", async () => {
    serve(base);
    renderAt(path, viewer);

    const section = (await screen.findByRole("heading", { level: 2, name: "Bestand" })).closest(
      "section",
    )!;
    const table = within(section).getByRole("table");
    expect(within(table).getAllByRole("columnheader").map(text)).toEqual(["Lagerort", "Menge"]);
    const rows = Array.from(table.querySelectorAll("tbody tr"));
    expect(rows.map((row) => Array.from(row.querySelectorAll("td")).map(text))).toEqual([
      ["Regal", "2,5"],
      ["Altlager (deaktiviert)", "1"],
    ]);
    expect(text(within(table).getByText("Gesamt").closest("tr")!)).toContain("3,5");
  });

  it("an article without stock says so and shows no table", async () => {
    serve({ ...base, stockTotal: 0, stock: { total: 0, locations: [] } });
    renderAt(path, viewer);

    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });
    expect(screen.getByText("Kein Bestand.")).toBeTruthy();
    expect(screen.queryByRole("table", { name: "Bestand" })).toBeNull();
  });

  it("the stock section has no axe violations", async () => {
    serve(base);
    renderAt(path, viewer);
    await screen.findByRole("heading", { level: 2, name: "Bestand" });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
