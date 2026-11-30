import { screen, within } from "@testing-library/react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, json, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract (specs/005-stockkeeping/contracts/ui-routes.md, "Start page"; tasks T084):
//   - h1 "Willkommen, {name}!", then four IndexTiles in sidebar order, only those the person may open.
//   - Lieferung erfassen / Umlagern / Korrektur with their lines; Lagerbewegungen with "{n} offen", "1 offen"
//     or "Keine offenen" from /api/stock-movements/open-count.
//   - without an active location the three entry tiles show "Noch kein Lagerort angelegt".

const LOCATION = "00000000-0000-0000-0000-0000000000e1";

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

/** The page content; the sidebar repeats the same links. */
const page = () => within(screen.getByRole("main"));

function serve({
  count = 3,
  locations = [{ id: LOCATION, name: "Regal", isActive: true, etag: '"l1"' }],
}: { count?: number; locations?: unknown[] } = {}) {
  fetchMock.mockImplementation((url: string) => {
    const path = url.split("?")[0] ?? url;
    if (path === "/api/stock-movements/open-count") return Promise.resolve(json(200, { count }));
    if (path === "/api/stock-locations") return Promise.resolve(json(200, locations));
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

describe("Kassa tile (T010)", () => {
  const cashier: CurrentUser = {
    ...admin,
    role: "User",
    permissions: ["sections.start.view", "sections.pos.view"] as CurrentUser["permissions"],
  };

  it("shows the Kassa tile with its line, linking to the selection page", async () => {
    renderAt("/start", cashier);

    const tile = await page().findByRole("link", { name: /Kassa/ });
    expect(tile.getAttribute("href")).toBe("/kassa");
    expect(text(tile)).toContain("Verkaufen und Kassa abschließen");
  });

  it("hides the Kassa tile without sections.pos.view", async () => {
    renderAt("/start", {
      ...cashier,
      permissions: ["sections.start.view"] as CurrentUser["permissions"],
    });

    expect(await page().findByRole("heading", { level: 1, name: /Willkommen/ })).toBeTruthy();
    expect(page().queryByRole("link", { name: /Kassa/ })).toBeNull();
  });
});

describe("Start page tiles (US7)", () => {
  it("shows the welcome line and the four tiles with their lines", async () => {
    serve();
    renderAt("/start", user);

    expect(
      await page().findByRole("heading", { level: 1, name: "Willkommen, Erika Muster!" }),
    ).toBeTruthy();
    const delivery = page().getByRole("link", { name: /Lieferung erfassen/ });
    expect(delivery.getAttribute("href")).toBe("/start/lieferung");
    expect(text(delivery)).toContain("Ware vom Lieferanten einbuchen");
    const transfer = page().getByRole("link", { name: /Umlagern/ });
    expect(transfer.getAttribute("href")).toBe("/start/umlagern");
    expect(text(transfer)).toContain("Ware zwischen Lagerorten verschieben");
    const correction = page().getByRole("link", { name: /Korrektur/ });
    expect(correction.getAttribute("href")).toBe("/start/korrektur");
    expect(text(correction)).toContain("Bestand berichtigen");
    const movements = page().getByRole("link", { name: /Lagerbewegungen/ });
    expect(movements.getAttribute("href")).toBe("/start/lagerbewegungen");
  });

  it("shows the open count of the drafts on the Lagerbewegungen tile", async () => {
    serve({ count: 3 });
    renderAt("/start", user);

    expect(await page().findByText("3 offen")).toBeTruthy();
  });

  it("uses the singular for one draft", async () => {
    serve({ count: 1 });
    renderAt("/start", user);

    expect(await page().findByText("1 offen")).toBeTruthy();
  });

  it("says so when no draft is open", async () => {
    serve({ count: 0 });
    renderAt("/start", user);

    expect(await page().findByText("Keine offenen")).toBeTruthy();
  });

  it("tells that no location exists on the three entry tiles", async () => {
    serve({ locations: [{ id: LOCATION, name: "Regal", isActive: false, etag: '"l1"' }] });
    renderAt("/start", user);

    const notes = await page().findAllByText("Noch kein Lagerort angelegt");
    expect(notes).toHaveLength(3);
    // The tiles keep their place.
    expect(
      page()
        .getByRole("link", { name: /Umlagern/ })
        .getAttribute("href"),
    ).toBe("/start/umlagern");
  });

  it("does not show the missing-location note when an active location exists", async () => {
    serve();
    renderAt("/start", user);
    await page().findByText("3 offen");

    expect(page().queryByText("Noch kein Lagerort angelegt")).toBeNull();
  });

  it("shows only the tiles the person may open", async () => {
    serve();
    renderAt("/start", {
      ...user,
      permissions: ["sections.start.view", "stockMovements.view"] as CurrentUser["permissions"],
    });

    await page().findByText("3 offen");
    expect(page().getByRole("link", { name: /Lagerbewegungen/ })).toBeTruthy();
    expect(page().queryByRole("link", { name: /Lieferung erfassen/ })).toBeNull();
    expect(page().queryByRole("link", { name: /Umlagern/ })).toBeNull();
    expect(page().queryByRole("link", { name: /Korrektur/ })).toBeNull();
  });

  it("has no axe violations", async () => {
    serve();
    renderAt("/start", user);
    await page().findByText("3 offen");

    expect((await axe(document.body)).violations).toEqual([]);
  });
});
