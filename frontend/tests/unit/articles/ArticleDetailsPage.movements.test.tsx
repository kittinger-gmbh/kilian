import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { setViewport } from "../shellTestUtils";
import { at, json, renderAt, text } from "../detailsTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Article details"; change plan C8):
//   - Collapsible h2 "Lagerbewegungen" below "Bestand", only with `stockMovements.view`, collapsed on opening.
//   - Loaded on the first expansion ("Wird geladen …", error with "Erneut versuchen", rows kept when folded again).
//   - Table Datum / Art / Grund / Lagerort / Änderung (signed) / Aktionen (eye link "{Titel} ansehen"), newest first.
//   - 50 per request; "Weitere laden" while more pages exist; "Noch keine Lagerbewegungen." when empty.

const id = "0195f6a0-0000-7000-8000-000000000001";
const vendorId = "00000000-0000-0000-0000-0000000000a1";
const categoryId = "00000000-0000-0000-0000-0000000000c2";
const MOVEMENT_1 = "0195f6a0-1111-7000-8000-000000000001";
const MOVEMENT_2 = "0195f6a0-1111-7000-8000-000000000002";
const MOVEMENT_3 = "0195f6a0-1111-7000-8000-000000000003";
const REGAL = "00000000-0000-0000-0000-0000000000e1";
const ALTLAGER = "00000000-0000-0000-0000-0000000000e3";

const article = {
  id,
  name: "Stumpenkerze rot",
  vendor: { id: vendorId, name: "Dekowelt", isActive: true },
  category: { id: categoryId, displayName: "Kerzen", isActive: true },
  buyingPrice: 3.98,
  sellingPrice: 10,
  isActive: true,
  stockTotal: 0,
  stock: { total: 0, locations: [] },
  eans: [],
  etag: '"2"',
  created: { at: at(1, 9, 0), by: "Erika Muster" },
  lastChanged: { at: at(4, 14, 5), by: "Max Beispiel" },
};

const row = (
  movementId: string,
  type: "delivery" | "transfer" | "correction",
  createdAt: string,
  finalizedAt: string,
  reason: string,
  location: { id: string; name: string; isActive: boolean },
  change: number,
) => ({
  movement: { id: movementId, type, status: "finalized", createdAt },
  finalizedAt,
  reason: { id: "r", name: reason, fixedKind: null },
  location,
  change,
});

const page1 = {
  items: [
    row(
      MOVEMENT_3,
      "correction",
      at(6, 8, 0),
      at(6, 8, 30),
      "Inventur",
      { id: ALTLAGER, name: "Altlager", isActive: false },
      -2,
    ),
    row(
      MOVEMENT_2,
      "transfer",
      at(5, 10, 0),
      at(5, 10, 15),
      "Umlagerung",
      { id: REGAL, name: "Regal", isActive: true },
      1.5,
    ),
  ],
  page: 1,
  pageSize: 50,
  pageCount: 2,
  matchCount: 3,
};

const page2 = {
  items: [
    row(
      MOVEMENT_1,
      "delivery",
      at(2, 9, 0),
      at(2, 9, 30),
      "Wareneingang",
      { id: REGAL, name: "Regal", isActive: true },
      5,
    ),
  ],
  page: 2,
  pageSize: 50,
  pageCount: 2,
  matchCount: 3,
};

const withMovements: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
    "stockMovements.view",
  ] as CurrentUser["permissions"],
};
const withoutMovements: CurrentUser = {
  ...withMovements,
  permissions: [
    "sections.start.view",
    "sections.articles.view",
    "articles.view",
  ] as CurrentUser["permissions"],
};

const fetchMock = vi.fn();
const path = `/artikelverwaltung/artikel/${id}`;
const movementCalls = () =>
  fetchMock.mock.calls.filter(([url]) => String(url).includes("/stock-movements"));

function serve(overrides: { movements?: (url: string) => Response } = {}) {
  fetchMock.mockImplementation((url: string) => {
    if (url === `/api/articles/${id}`) return Promise.resolve(json(200, article, { ETag: '"2"' }));
    if (url === `/api/articles/${id}/history`) return Promise.resolve(json(200, []));
    if (url.startsWith(`/api/articles/${id}/stock-movements`)) {
      if (overrides.movements) return Promise.resolve(overrides.movements(url));
      return Promise.resolve(json(200, url.endsWith("page=2") ? page2 : page1));
    }
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

const toggle = () => screen.getByRole("button", { name: "Lagerbewegungen" });
async function expand() {
  await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });
  await userEvent.click(toggle());
}

beforeEach(() => {
  setViewport(false);
  vi.stubGlobal("fetch", fetchMock);
});
afterEach(() => {
  fetchMock.mockReset();
  vi.unstubAllGlobals();
});

describe("Article details: Lagerbewegungen (change plan C8)", () => {
  it("is collapsed on opening, below the stock, and sends no request", async () => {
    serve();
    renderAt(path, withMovements);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });

    expect(toggle().getAttribute("aria-expanded")).toBe("false");
    const stock = screen.getByRole("heading", { level: 2, name: "Bestand" });
    const movements = screen.getByRole("heading", { level: 2, name: "Lagerbewegungen" });
    const history = screen.getByRole("heading", { level: 2, name: "Verlauf" });
    expect(
      stock.compareDocumentPosition(movements) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect(
      movements.compareDocumentPosition(history) & Node.DOCUMENT_POSITION_FOLLOWING,
    ).toBeTruthy();
    expect(movementCalls()).toHaveLength(0);
  });

  it("is not shown without stockMovements.view", async () => {
    serve();
    renderAt(path, withoutMovements);
    await screen.findByRole("heading", { level: 1, name: "Stumpenkerze rot" });

    expect(screen.queryByRole("heading", { name: "Lagerbewegungen" })).toBeNull();
    expect(movementCalls()).toHaveLength(0);
  });

  it("loads the first page on the first expansion and shows the rows, signed and linked", async () => {
    serve();
    renderAt(path, withMovements);
    await expand();

    const region = await screen.findByRole("region", { name: "Lagerbewegungen" });
    const table = await within(region).findByRole("table");
    expect(within(table).getAllByRole("columnheader").map(text)).toEqual([
      "Datum",
      "Art",
      "Grund",
      "Lagerort",
      "Änderung",
      "Aktionen",
    ]);
    const rows = Array.from(table.querySelectorAll("tbody tr"));
    expect(rows.map((r) => Array.from(r.querySelectorAll("td")).map(text))).toEqual([
      ["06.03.2026 08:30", "Korrektur", "Inventur", "Altlager (deaktiviert)", "−2", ""],
      ["05.03.2026 10:15", "Umlagerung", "Umlagerung", "Regal", "+1,5", ""],
    ]);
    const link = within(region).getByRole("link", {
      name: "Korrektur vom 06.03.2026, 08:00 ansehen",
    });
    expect(link.getAttribute("href")).toBe(`/start/lagerbewegungen/${MOVEMENT_3}`);
    expect(
      within(region)
        .getByRole("link", { name: "Umlagerung vom 05.03.2026, 10:00 ansehen" })
        .getAttribute("href"),
    ).toBe(`/start/lagerbewegungen/${MOVEMENT_2}`);
    expect(movementCalls().map(([url]) => url)).toEqual([
      `/api/articles/${id}/stock-movements?page=1`,
    ]);
  });

  it("shows the loading text while the request runs", async () => {
    let finish: (response: Response) => void = () => {};
    fetchMock.mockImplementation((url: string) => {
      if (url === `/api/articles/${id}`)
        return Promise.resolve(json(200, article, { ETag: '"2"' }));
      if (url.endsWith("/history")) return Promise.resolve(json(200, []));
      return new Promise<Response>((resolve) => {
        finish = resolve;
      });
    });
    renderAt(path, withMovements);
    await expand();

    const region = screen.getByRole("region", { name: "Lagerbewegungen" });
    expect(within(region).getByText("Wird geladen …")).toBeTruthy();
    finish(json(200, { ...page1, pageCount: 1 }));
    expect(await within(region).findByRole("table")).toBeTruthy();
    expect(within(region).queryByText("Wird geladen …")).toBeNull();
  });

  it("loads once: folding and expanding again keeps the rows and sends no new request", async () => {
    serve();
    renderAt(path, withMovements);
    await expand();
    await screen.findByRole("table", { name: "Lagerbewegungen" });

    await userEvent.click(toggle());
    expect(screen.queryByRole("table")).toBeNull();
    await userEvent.click(toggle());

    expect(await screen.findByRole("table", { name: "Lagerbewegungen" })).toBeTruthy();
    expect(movementCalls()).toHaveLength(1);
  });

  it("pages with 'Weitere laden': appends page 2 and removes the button on the last page", async () => {
    serve();
    renderAt(path, withMovements);
    await expand();
    const region = await screen.findByRole("region", { name: "Lagerbewegungen" });
    await within(region).findByRole("table");

    await userEvent.click(within(region).getByRole("button", { name: "Weitere laden" }));

    await waitFor(() => expect(within(region).getAllByRole("row")).toHaveLength(1 + 3));
    expect(movementCalls().map(([url]) => url)).toEqual([
      `/api/articles/${id}/stock-movements?page=1`,
      `/api/articles/${id}/stock-movements?page=2`,
    ]);
    const bodyRows = Array.from(within(region).getByRole("table").querySelectorAll("tbody tr"));
    expect(text(bodyRows[2]!)).toContain("Lieferung");
    expect(text(bodyRows[2]!)).toContain("+5");
    expect(within(region).queryByRole("button", { name: "Weitere laden" })).toBeNull();
  });

  it("offers no 'Weitere laden' with a single page", async () => {
    serve({ movements: () => json(200, { ...page1, pageCount: 1, matchCount: 2 }) });
    renderAt(path, withMovements);
    await expand();
    await screen.findByRole("table", { name: "Lagerbewegungen" });

    expect(screen.queryByRole("button", { name: "Weitere laden" })).toBeNull();
  });

  it("says so when the article has no movements", async () => {
    serve({
      movements: () => json(200, { items: [], page: 1, pageSize: 50, pageCount: 1, matchCount: 0 }),
    });
    renderAt(path, withMovements);
    await expand();

    expect(await screen.findByText("Noch keine Lagerbewegungen.")).toBeTruthy();
    expect(screen.queryByRole("table", { name: "Lagerbewegungen" })).toBeNull();
  });

  it("shows an error and loads again on 'Erneut versuchen'", async () => {
    let first = true;
    serve({
      movements: () => {
        if (first) {
          first = false;
          return new Response(null, { status: 500 });
        }
        return json(200, { ...page1, pageCount: 1 });
      },
    });
    renderAt(path, withMovements);
    await expand();

    const region = screen.getByRole("region", { name: "Lagerbewegungen" });
    expect(
      await within(region).findByText("Die Lagerbewegungen konnten nicht geladen werden."),
    ).toBeTruthy();
    await userEvent.click(within(region).getByRole("button", { name: "Erneut versuchen" }));

    expect(await within(region).findByRole("table")).toBeTruthy();
    expect(movementCalls()).toHaveLength(2);
  });

  it("keeps the rows and names the failure when 'Weitere laden' fails", async () => {
    serve({
      movements: (url) =>
        url.endsWith("page=2") ? new Response(null, { status: 500 }) : json(200, page1),
    });
    renderAt(path, withMovements);
    await expand();
    const region = await screen.findByRole("region", { name: "Lagerbewegungen" });
    await within(region).findByRole("table");

    await userEvent.click(within(region).getByRole("button", { name: "Weitere laden" }));

    expect(await within(region).findByRole("alert")).toBeTruthy();
    expect(within(region).getAllByRole("row")).toHaveLength(1 + 2);
  });

  it("has no axe violations expanded", async () => {
    serve();
    renderAt(path, withMovements);
    await expand();
    await screen.findByRole("table", { name: "Lagerbewegungen" });

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
