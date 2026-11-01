import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { renderApp, setViewport } from "../shellTestUtils";

const base = { id: "00000000-0000-0000-0000-000000000001", displayName: "Erika Muster" };
const MOVEMENT_ID = "0195f6a0-0000-7000-8000-000000000002";

/** A User as the backend grants it (research R1): start, stock view and edit, no master data management. */
const stockUser: CurrentUser = {
  ...base,
  role: "User",
  permissions: [
    "sections.start.view",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

/** An Admin with the stock master data permissions (research R1). */
const stockAdmin: CurrentUser = {
  ...base,
  role: "Admin",
  permissions: [
    "sections.start.view",
    "sections.admin.view",
    "vendors.manage",
    "taxRates.manage",
    "proceedsAccounts.manage",
    "categories.manage",
    "stockLocations.view",
    "stockLocations.manage",
    "movementReasons.view",
    "movementReasons.manage",
    "stockMovements.view",
    "stockMovements.edit",
  ] as CurrentUser["permissions"],
};

const sidebar = () => screen.getByRole("complementary", { name: "Aktionen" });

function sidebarLinks() {
  return within(sidebar())
    .getAllByRole("link")
    .map((link) => link.textContent);
}

describe("stock routes for a User", () => {
  beforeEach(() => setViewport(false));

  it("lists Lieferung erfassen, Umlagern, Korrektur and Lagerbewegungen in the Start sidebar in this order", () => {
    renderApp("/start", stockUser);
    expect(sidebarLinks()).toEqual([
      "Lieferung erfassen",
      "Umlagern",
      "Korrektur",
      "Lagerbewegungen",
    ]);
  });

  it("hides the three entry links without stockMovements.edit", () => {
    renderApp("/start", {
      ...stockUser,
      permissions: ["sections.start.view", "stockMovements.view"] as CurrentUser["permissions"],
    });
    expect(sidebarLinks()).toEqual(["Lagerbewegungen"]);
  });

  it("marks Lagerbewegungen as current on a movement details path", () => {
    renderApp(`/start/lagerbewegungen/${MOVEMENT_ID}`, stockUser);
    expect(
      within(sidebar()).getByRole("link", { name: "Lagerbewegungen" }).getAttribute("aria-current"),
    ).toBe("page");
  });

  it("lists the stock entries as sub-entries in the phone menu", async () => {
    setViewport(true);
    renderApp("/start", stockUser);
    await userEvent.click(screen.getByRole("button", { name: "Menü öffnen" }));
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Start", "Lieferung erfassen", "Umlagern", "Korrektur", "Lagerbewegungen"]);
  });

  it.each([
    ["/start/lieferung", "Lieferung erfassen – KILIAN"],
    ["/start/umlagern", "Umlagern – KILIAN"],
    ["/start/korrektur", "Korrektur – KILIAN"],
    ["/start/lagerbewegungen", "Lagerbewegungen – KILIAN"],
  ])("sets the document title of %s", async (path, title) => {
    renderApp(path, stockUser);
    await waitFor(() => expect(document.title).toBe(title));
  });

  it("has no accessibility violations on the delivery editor", async () => {
    renderApp("/start/lieferung", stockUser);
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("stock master data routes for an Admin", () => {
  beforeEach(() => setViewport(false));

  it("lists Lagerorte and Bewegungsgründe after Kategorien in the Admin sidebar", () => {
    renderApp("/admin/kategorien", stockAdmin);
    expect(sidebarLinks()).toEqual([
      "Lieferanten",
      "Steuersätze",
      "Erlöskonten",
      "Kategorien",
      "Lagerorte",
      "Bewegungsgründe",
    ]);
  });

  it("hides Lagerorte and Bewegungsgründe without their manage permissions", () => {
    renderApp("/admin/kategorien", {
      ...stockAdmin,
      role: "User",
      permissions: [
        "sections.admin.view",
        "categories.manage",
        "stockLocations.view",
        "movementReasons.view",
      ] as CurrentUser["permissions"],
    });
    expect(sidebarLinks()).toEqual(["Kategorien"]);
  });

  it.each([
    ["/admin/lagerorte", "Lagerorte – KILIAN"],
    ["/admin/bewegungsgruende", "Bewegungsgründe – KILIAN"],
  ])("sets the document title of %s", async (path, title) => {
    renderApp(path, stockAdmin);
    await waitFor(() => expect(document.title).toBe(title));
  });
});
