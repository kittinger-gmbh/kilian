import { screen, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { setViewport } from "./shellTestUtils";
import { admin, json, renderAt } from "./detailsTestUtils";

const fetchMock = vi.fn();

function serve(lists: Record<string, { isActive: boolean }[]>) {
  fetchMock.mockImplementation((input: RequestInfo | URL) => {
    const url = new URL(String(input), "http://localhost").pathname;
    const list = lists[url];
    return Promise.resolve(list ? json(200, list) : new Response(null, { status: 500 }));
  });
}

/** The company data endpoint answers with the completeness only; the other lists are missing. */
function serveCompany(profile: { complete: boolean }) {
  fetchMock.mockImplementation((input: RequestInfo | URL) => {
    const url = new URL(String(input), "http://localhost").pathname;
    return Promise.resolve(
      url === "/api/company-profile" ? json(200, profile) : new Response(null, { status: 500 }),
    );
  });
}

const items = (active: number, inactive = 0) => [
  ...Array.from({ length: active }, () => ({ isActive: true })),
  ...Array.from({ length: inactive }, () => ({ isActive: false })),
];

describe("Admin index page", () => {
  beforeEach(() => {
    setViewport(false);
    vi.stubGlobal("fetch", fetchMock);
  });
  afterEach(() => {
    fetchMock.mockReset();
    vi.unstubAllGlobals();
  });

  it("shows a tile per maintenance page with the number of active items", async () => {
    serve({
      "/api/vendors": items(12, 3),
      "/api/tax-rates": items(1, 2),
      "/api/proceeds-accounts": items(0, 1),
      "/api/registers": items(2, 1),
      "/api/card-terminals": [{ isActive: true }, { isActive: false }],
      "/api/categories": items(7),
      "/api/stock-locations": items(2, 1),
      "/api/movement-reasons": items(4),
      "/api/printers": [{ isActive: true }, { isActive: true }],
    });
    renderAt("/admin");

    const main = screen.getByRole("main");
    expect(
      within(main)
        .getAllByRole("link")
        .map((a) => a.getAttribute("href")),
    ).toEqual([
      "/admin/firmendaten",
      "/admin/lieferanten",
      "/admin/steuersaetze",
      "/admin/konten",
      "/admin/kassen",
      "/admin/kartenterminals",
      "/admin/kategorien",
      "/admin/lagerorte",
      "/admin/bewegungsgruende",
      "/admin/drucker",
      "/admin/rabattstufen",
      "/admin/kunden-aufbewahrung",
    ]);
    expect(await within(main).findByRole("link", { name: /Lieferanten.*12 aktiv/ })).toBeTruthy();
    expect(await within(main).findByRole("link", { name: /Steuersätze.*1 aktiv/ })).toBeTruthy();
    expect(await within(main).findByRole("link", { name: /Konten.*0 aktiv/ })).toBeTruthy();
    expect(await within(main).findByRole("link", { name: /Kassen.*2 aktiv/ })).toBeTruthy();
    expect(
      await within(main).findByRole("link", { name: /Kartenterminals.*1 aktiv/ }),
    ).toBeTruthy();
    expect(await within(main).findByRole("link", { name: /Kategorien.*7 aktiv/ })).toBeTruthy();
    expect(await within(main).findByRole("link", { name: /Lagerorte.*2 aktiv/ })).toBeTruthy();
    expect(
      await within(main).findByRole("link", { name: /Bewegungsgründe.*4 aktiv/ }),
    ).toBeTruthy();
  });

  it("shows the Firmendaten tile as Unvollständig with the data incomplete", async () => {
    serveCompany({ complete: false });
    renderAt("/admin");
    const tile = await within(screen.getByRole("main")).findByRole("link", {
      name: /Firmendaten.*Unvollständig/,
    });
    expect(tile.getAttribute("href")).toBe("/admin/firmendaten");
  });

  it("shows the Firmendaten tile as Vollständig with the data complete", async () => {
    serveCompany({ complete: true });
    renderAt("/admin");
    expect(
      await within(screen.getByRole("main")).findByRole("link", {
        name: /Firmendaten.*Vollständig/,
      }),
    ).toBeTruthy();
  });

  it("shows the Drucker tile with the number of printers set up, for Admins", async () => {
    serve({
      "/api/printers": [{ isActive: true }, { isActive: true }, { isActive: true }],
    });
    renderAt("/admin");

    const main = screen.getByRole("main");
    const tile = await within(main).findByRole("link", { name: /Drucker.*3 eingerichtet/ });
    expect(tile.getAttribute("href")).toBe("/admin/drucker");
    expect(fetchMock.mock.calls.map((call) => String(call[0]))).toContain("/api/printers");
  });

  it("hides the Drucker tile without printers.manage and sends no request for it", async () => {
    serve({ "/api/printers": items(2) });
    renderAt("/admin", {
      ...admin,
      permissions: ["sections.start.view", "sections.admin.view", "printers.view"],
    });
    const main = screen.getByRole("main");
    expect(within(main).queryByRole("link", { name: /Drucker/ })).toBeNull();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("only offers the pages the user may manage", async () => {
    serve({ "/api/vendors": items(2) });
    renderAt("/admin", {
      ...admin,
      permissions: ["sections.start.view", "sections.admin.view", "vendors.manage"],
    });
    const main = screen.getByRole("main");
    expect(within(main).getAllByRole("link")).toHaveLength(1);
    expect(await within(main).findByRole("link", { name: /2 aktiv/ })).toBeTruthy();
    expect(fetchMock.mock.calls.map((call) => String(call[0]))).toEqual(["/api/vendors"]);
  });

  it("shows the Rabattstufen tile with the number of levels, for discountLevels.manage", async () => {
    serve({ "/api/discount-levels": items(3) });
    renderAt("/admin");
    const main = screen.getByRole("main");
    const tile = await within(main).findByRole("link", { name: /Rabattstufen.*3 Stufen/ });
    expect(tile.getAttribute("href")).toBe("/admin/rabattstufen");
  });

  it("shows the Aufbewahrungsfristen tile for customers.manage", () => {
    serve({});
    renderAt("/admin", {
      ...admin,
      permissions: ["sections.start.view", "sections.admin.view", "customers.manage"],
    });
    const main = screen.getByRole("main");
    const tile = within(main).getByRole("link", { name: "Aufbewahrungsfristen" });
    expect(tile.getAttribute("href")).toBe("/admin/kunden-aufbewahrung");
    expect(within(main).queryByRole("link", { name: /Rabattstufen/ })).toBeNull();
  });

  it("hides the Kunden tiles without discountLevels.manage or customers.manage", () => {
    serve({ "/api/discount-levels": items(2) });
    renderAt("/admin", {
      ...admin,
      permissions: ["sections.start.view", "sections.admin.view", "customers.view"],
    });
    const main = screen.getByRole("main");
    expect(within(main).queryByRole("link", { name: /Rabattstufen/ })).toBeNull();
    expect(within(main).queryByRole("link", { name: /Aufbewahrungsfristen/ })).toBeNull();
    expect(fetchMock.mock.calls.map((call) => String(call[0]))).not.toContain(
      "/api/discount-levels",
    );
  });

  it("keeps the tile without a count when the list cannot be read", async () => {
    serve({});
    renderAt("/admin");
    const main = screen.getByRole("main");
    const tile = await within(main).findByRole("link", { name: "Lieferanten" });
    expect(tile.textContent).toBe("Lieferanten");
  });
});
