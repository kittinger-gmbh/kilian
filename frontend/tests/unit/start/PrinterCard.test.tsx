import { screen, within } from "@testing-library/react";
import { axe } from "vitest-axe";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { admin, json, plainUser, renderAt, text } from "../detailsTestUtils";
import { setViewport } from "../shellTestUtils";

// Contract: ui-routes.md "Start page card": a card "Drucker" at the bottom of /start with one row per printer (name, the
// "Standarddrucker" badge, the status badge), each row linking to /drucker/:id; none: "Kein Drucker eingerichtet." (Admins:
// link "Drucker einrichten" to /admin/drucker). Polled every 15 s; hidden without printers.view.

const printers = [
  {
    id: "p1",
    name: "Laden",
    model: "LW450",
    type: "label",
    isDefault: true,
    status: "ready",
    statusMessage: null,
    statusReportedAt: null,
    available: true,
    certificateNotAfter: null,
  },
  {
    id: "p2",
    name: "Lager Keller",
    model: "LW450",
    type: "label",
    isDefault: false,
    status: "notConnected",
    statusMessage: null,
    statusReportedAt: null,
    available: false,
    certificateNotAfter: null,
  },
];

const viewer: CurrentUser = {
  ...plainUser,
  permissions: ["sections.start.view", "printers.view"] as CurrentUser["permissions"],
};

const fetchMock = vi.fn();

function serve(list: unknown[]) {
  fetchMock.mockImplementation((url: string) => {
    if (String(url).startsWith("/api/printers")) return Promise.resolve(json(200, list));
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

describe("Drucker card on the start page", () => {
  it("lists every printer with its badges, each row linking to the printer page", async () => {
    serve(printers);
    renderAt("/start", viewer);

    const card = (await screen.findByRole("heading", { level: 2, name: "Drucker" })).closest(
      "section",
    );
    const scope = within(card as HTMLElement);
    const laden = await scope.findByRole("link", { name: /Laden/ });
    expect(laden.getAttribute("href")).toBe("/drucker/p1");
    expect(text(laden)).toContain("Standarddrucker");
    expect(text(laden)).toContain("Bereit");
    const keller = scope.getByRole("link", { name: /Lager Keller/ });
    expect(keller.getAttribute("href")).toBe("/drucker/p2");
    expect(text(keller)).toContain("Nicht verbunden");
  });

  it("shows a Bondrucker with Kein Papier and without the default mark (feature 012)", async () => {
    serve([
      {
        id: "p3",
        name: "Bondrucker Theke",
        model: "TSP143",
        type: "receipt",
        isDefault: false,
        status: "noLabels",
        statusMessage: null,
        statusReportedAt: null,
        available: true,
        certificateNotAfter: null,
      },
    ]);
    renderAt("/start", viewer);

    const card = (await screen.findByRole("heading", { level: 2, name: "Drucker" })).closest(
      "section",
    );
    const row = await within(card as HTMLElement).findByRole("link", { name: /Bondrucker Theke/ });
    expect(row.getAttribute("href")).toBe("/drucker/p3");
    expect(text(row)).toContain("Kein Papier");
    expect(text(row)).not.toContain("Standarddrucker");
  });

  it("says that no printer is set up, with a link for Admins", async () => {
    serve([]);
    renderAt("/start", {
      ...admin,
      permissions: [
        ...admin.permissions,
        "sections.start.view",
        "printers.view",
      ] as CurrentUser["permissions"],
    });

    expect(await screen.findByText("Kein Drucker eingerichtet.")).toBeTruthy();
    expect(screen.getByRole("link", { name: "Drucker einrichten" }).getAttribute("href")).toBe(
      "/admin/drucker",
    );
  });

  it("says that no printer is set up without the admin link for Users", async () => {
    serve([]);
    renderAt("/start", viewer);

    expect(await screen.findByText("Kein Drucker eingerichtet.")).toBeTruthy();
    expect(screen.queryByRole("link", { name: "Drucker einrichten" })).toBeNull();
  });

  it("is hidden without printers.view and sends no request for printers", async () => {
    serve(printers);
    renderAt("/start", {
      ...viewer,
      permissions: ["sections.start.view"] as CurrentUser["permissions"],
    });

    expect(await screen.findByRole("heading", { level: 1, name: /Willkommen/ })).toBeTruthy();
    expect(screen.queryByRole("heading", { level: 2, name: "Drucker" })).toBeNull();
    expect(fetchMock.mock.calls.some(([url]) => String(url).startsWith("/api/printers"))).toBe(
      false,
    );
  });

  it("has no accessibility violations", async () => {
    serve(printers);
    renderAt("/start", viewer);
    await screen.findByRole("link", { name: /Laden/ });

    const results = await axe(document.body);
    expect(results.violations).toEqual([]);
  });
});
