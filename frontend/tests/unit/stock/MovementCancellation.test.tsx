// Red until T131 (frontend/src/sections/stock/MovementDetailsPage.tsx) shows the link of a cancellation movement.
// Contract: ui-routes.md "Changes in other screens" (Lagerbewegungen: "Aus Storno {Nr}" as link, no "Stornieren"),
// spec FR-030c, FR-030f. The sale movement counterpart is covered by MovementSale.test.tsx.
import { screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, at, json, renderAt } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

const REGAL = "00000000-0000-0000-0000-0000000000e1";
const REGISTER = "0195f6a0-0000-7000-8000-000000000001";
const STORNO = "0195f6a0-0000-7000-8000-0000000000f5";
const CANCELLATION = "0195f6a0-0000-7000-8000-0000000000f6";
const STORNO_REASON = "00000000-0000-7000-8000-000000000009";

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

function serveCancellationMovement() {
  const details = {
    id: STORNO,
    type: "sale",
    status: "finalized",
    createdAt: at(14, 10, 30),
    date: at(14, 10, 30),
    reason: { id: STORNO_REASON, name: "Storno", fixedKind: "sale" },
    sources: [{ id: REGAL, name: "Regal", isActive: true }],
    destinations: [],
    lines: [],
    locations: [{ id: REGAL, name: "Regal", isActive: true }],
    created: { at: at(14, 10, 30), by: "Erika Muster" },
    lastChanged: { at: at(14, 10, 30), by: "Erika Muster" },
    finalized: { at: at(14, 10, 30), by: "Erika Muster" },
    registerTransaction: {
      registerId: REGISTER,
      registerName: "Kasse 1",
      transactionId: CANCELLATION,
      number: 4,
      kind: "cancellation",
    },
    etag: '"st1"',
  };
  fetchMock.mockImplementation((url: string, init?: RequestInit) => {
    const method = init?.method ?? "GET";
    const path = url.split("?")[0] ?? url;
    if (method === "GET" && path === `/api/stock-movements/${STORNO}`)
      return Promise.resolve(json(200, details, { ETag: '"st1"' }));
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

describe("cancellation movements in the stock details", () => {
  it("links the register transaction as Aus Storno {Nr} and never offers Stornieren", async () => {
    serveCancellationMovement();
    renderAt(`/start/lagerbewegungen/${STORNO}`, user);

    const link = await screen.findByRole("link", { name: "Aus Storno 4" });
    expect(link.getAttribute("href")).toBe(`/kassa/${REGISTER}/buchungen/${CANCELLATION}`);
    expect(screen.queryByRole("button", { name: "Stornieren" })).toBeNull();
  });
});
