// Red until T078 (frontend/src/sections/stock/): sale movements are not labelled, filterable or linked yet.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Changes in other screens" (Lagerbewegungen), spec FR-034, US1.
import { screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";
import { optionTextsOf } from "../selectHelpers";

const REGAL = "00000000-0000-0000-0000-0000000000e1";
const REGISTER = "0195f6a0-0000-7000-8000-000000000001";
const SALE = "0195f6a0-0000-7000-8000-0000000000f1";
const TRANSACTION = "0195f6a0-0000-7000-8000-0000000000f2";
const VERKAUF = "00000000-0000-7000-8000-000000000003";

const saleLink = {
  registerId: REGISTER,
  registerName: "Kasse 1",
  transactionId: TRANSACTION,
  number: 2,
  kind: "sale",
};

const saleRow = {
  id: SALE,
  type: "sale",
  status: "finalized",
  createdAt: at(14, 10, 0),
  date: at(14, 10, 0),
  reason: { id: VERKAUF, name: "Verkauf", fixedKind: "sale" },
  sources: [],
  destinations: [{ id: REGAL, name: "Regal", isActive: true }],
  totalQuantity: 2,
  registerTransaction: saleLink,
  etag: '"s1"',
};

const user: CurrentUser = {
  ...admin,
  role: "User",
  permissions: [
    "sections.start.view",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

let fetchMock: ReturnType<typeof vi.fn>;

function serveList() {
  fetchMock.mockImplementation((url: string) => {
    const path = url.split("?")[0] ?? url;
    if (path === "/api/stock-movements")
      return Promise.resolve(
        json(200, {
          open: [],
          finalized: { items: [saleRow], page: 1, pageSize: 50, pageCount: 1, matchCount: 1 },
        }),
      );
    if (path === "/api/vendors" || path === "/api/movement-reasons")
      return Promise.resolve(json(200, []));
    if (path === "/api/stock-locations")
      return Promise.resolve(
        json(200, [{ id: REGAL, name: "Regal", isActive: true, etag: '"l1"' }]),
      );
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

function serveDetails() {
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === `/api/stock-movements/${SALE}`)
      return Promise.resolve(
        json(
          200,
          {
            ...saleRow,
            lines: [],
            locations: [{ id: REGAL, name: "Regal", isActive: true }],
            created: { at: at(14, 9, 59), by: "Erika Muster" },
            lastChanged: { at: at(14, 10, 0), by: "Erika Muster" },
            finalized: { at: at(14, 10, 0), by: "Erika Muster" },
          },
          { ETag: '"s1"' },
        ),
      );
    if (method === "GET" && path.endsWith("/history")) return Promise.resolve(json(200, []));
    if (method === "GET" && path === "/api/stock-locations")
      return Promise.resolve(
        json(200, [{ id: REGAL, name: "Regal", isActive: true, etag: '"l1"' }]),
      );
    return Promise.resolve(new Response(null, { status: 404 }));
  });
}

beforeEach(() => {
  setViewport(false);
  fetchMock = vi.fn();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("sale movements in the list", () => {
  it("labels a sale Verkauf and links it to its details", async () => {
    serveList();
    renderAt("/start/lagerbewegungen", user);

    const link = await screen.findByRole("link", {
      name: /^Verkauf vom 14\.03\.2026, 10:00 ansehen$/,
    });
    expect(link.getAttribute("href")).toBe(`/start/lagerbewegungen/${SALE}`);
  });

  it("offers Verkauf in the Art filter", async () => {
    serveList();
    renderAt("/start/lagerbewegungen", user);
    await screen.findByRole("heading", { level: 2, name: "Abgeschlossen" });

    const art = screen.getByRole("combobox", { name: /^(Filter )?Art/ });
    expect(await optionTextsOf(art)).toContain("Verkauf");
  });
});

describe("sale movement details", () => {
  it("titles a sale Verkauf and links the register transaction Aus Verkauf {Nr} ({Kassa})", async () => {
    serveDetails();
    renderAt(`/start/lagerbewegungen/${SALE}`, user);

    expect(
      await screen.findByRole("heading", { level: 1, name: /^Verkauf vom 14\.03\.2026, 10:00/ }),
    ).toBeTruthy();
    const link = screen.getByRole("link", { name: "Aus Verkauf 2 (Kasse 1)" });
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER}/buchungen/${TRANSACTION}`);
    const data = screen.getByText("Art", { selector: "dt" }).closest("dl")!;
    expect(text(data)).toContain("Verkauf");
  });

  it("offers no Stornieren for a sale, even to people who may edit", async () => {
    serveDetails();
    renderAt(`/start/lagerbewegungen/${SALE}`, user);
    await screen.findByRole("heading", { level: 1, name: /^Verkauf vom/ });

    expect(screen.queryByRole("button", { name: "Stornieren" })).toBeNull();
  });
});
