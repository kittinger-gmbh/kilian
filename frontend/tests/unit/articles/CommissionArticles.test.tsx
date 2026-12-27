import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { ArticleTable } from "../../../src/sections/articles/ArticleTable";
import { admin, at, json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Feature 017 (Kommissionsware), US4, FR-018 and FR-019; contracts/ui-routes.md "Artikelverwaltung":
//   - the details of a commission article show no "Bestand" block and name the article "Kommissionsware" next to its category;
//   - "Lagerbewegungen" lists the sales and cancellations with the column "Anzahl" instead of "Änderung";
//   - the list shows "–" for the stock of a commission article (stockTotal null).

const id = "0195f6a0-0000-7000-8000-0000000000c1";
const vendorId = "00000000-0000-0000-0000-0000000000a1";
const categoryId = "00000000-0000-0000-0000-0000000000c3";
const REGAL = "00000000-0000-0000-0000-0000000000e1";

const commission = {
  id,
  name: "Karten, freier Preis",
  manufacturerNumber: null,
  vendor: { id: vendorId, name: "Dekowelt", isActive: true },
  category: { id: categoryId, displayName: "Kommissionsware | Karten", isActive: true },
  buyingPrice: null,
  sellingPrice: null,
  valuation: null,
  isActive: true,
  stockTotal: null,
  customerDiscountEligible: true,
  isCommission: true,
  eans: [],
  etag: '"3"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
  stock: { total: 0, locations: [] },
};

const movementPage = {
  items: [
    {
      movement: { id: "0195f6a0-0000-7000-8000-0000000000d1", type: "sale" },
      finalizedAt: at(2, 10, 0),
      reason: { id: "00000000-0000-7000-8000-000000000009", name: "Verkauf" },
      location: { id: REGAL, name: "Regal", isActive: true },
      change: 0,
      count: 3,
    },
    {
      movement: { id: "0195f6a0-0000-7000-8000-0000000000d2", type: "sale" },
      finalizedAt: at(3, 10, 0),
      reason: { id: "00000000-0000-7000-8000-000000000009", name: "Verkauf" },
      location: { id: REGAL, name: "Regal", isActive: true },
      change: 0,
      count: -1,
    },
  ],
  page: 1,
  pageSize: 50,
  pageCount: 1,
  matchCount: 2,
  totalCount: 2,
};

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "articles.view",
    "stockMovements.view",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;
beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn((url: string) => {
    if (url === `/api/articles/${id}`)
      return Promise.resolve(json(200, commission, { ETag: '"3"' }));
    if (url === `/api/articles/${id}/history`) return Promise.resolve(json(200, []));
    if (url.startsWith(`/api/articles/${id}/stock-movements`))
      return Promise.resolve(json(200, movementPage));
    return Promise.resolve(new Response(null, { status: 404 }));
  });
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  vi.unstubAllGlobals();
});

describe("Commission article details (US4, FR-019)", () => {
  it("shows no Bestand block and names the article Kommissionsware next to its category", async () => {
    renderAt(`/artikel/${id}`, user);

    await screen.findByRole("heading", { level: 1, name: "Karten, freier Preis" });
    expect(screen.queryByRole("heading", { level: 2, name: "Bestand" })).toBeNull();
    expect(screen.getByText("Kommissionsware", { selector: "span, td, dd, li, p" })).toBeTruthy();
  });

  it("lists the sales with the column Anzahl instead of Änderung, and no stock change", async () => {
    renderAt(`/artikel/${id}`, user);
    await screen.findByRole("heading", { level: 1, name: "Karten, freier Preis" });

    await userEvent.click(screen.getByRole("button", { name: "Lagerbewegungen" }));

    const table = await screen.findByRole("table", { name: "Lagerbewegungen" });
    const headers = within(table)
      .getAllByRole("columnheader")
      .map((cell) => text(cell));
    expect(headers).toContain("Anzahl");
    expect(headers).not.toContain("Änderung");
    const rows = within(table).getAllByRole("row").slice(1);
    expect(text(rows[0]!)).toContain("+3");
    expect(text(rows[1]!)).toContain("−1");
  });
});

describe("Commission article in the article list (US4, FR-018)", () => {
  it("shows a dash in the Bestand column and the free price", () => {
    render(
      <MemoryRouter>
        <ArticleTable articles={[commission]} mode="list" />
      </MemoryRouter>,
    );

    const row = screen.getByRole("row", { name: /Karten, freier Preis/ });
    expect(text(row)).toContain("–");
    expect(text(row)).toContain("freier Preis");
  });
});
