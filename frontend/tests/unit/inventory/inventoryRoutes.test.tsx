import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { beforeEach, describe, expect, it } from "vitest";
import { axe } from "vitest-axe";
import type { CurrentUser } from "../../../src/session/sessionContext";
import { renderApp, setViewport } from "../shellTestUtils";

const base = { id: "00000000-0000-0000-0000-000000000001", displayName: "Erika Muster" };
const RUN_ID = "0195f6a0-0000-7000-8000-000000000010";

/** A User as the backend grants it (research R1): the section and the run pages, no management. */
const inventoryUser: CurrentUser = {
  ...base,
  role: "User",
  permissions: ["sections.inventory.view", "inventory.view", "inventory.count"],
};

/** An Admin: everything the User has plus the management permission. */
const inventoryAdmin: CurrentUser = {
  ...base,
  role: "Admin",
  permissions: [
    "sections.articles.view",
    "sections.inventory.view",
    "inventory.view",
    "inventory.count",
    "inventory.manage",
    "articles.view",
  ],
};

/** Without any inventory permission. */
const noInventory: CurrentUser = {
  ...base,
  role: "User",
  permissions: ["sections.start.view", "stockMovements.view"],
};

const sidebar = () => screen.getByRole("complementary", { name: "Aktionen" });

function sidebarLinks() {
  return within(sidebar())
    .getAllByRole("link")
    .map((link) => link.textContent);
}

describe("header and sidebar of the Inventur section", () => {
  beforeEach(() => setViewport(false));

  it("shows Inventur after Artikelverwaltung in the header", () => {
    renderApp("/artikelverwaltung/artikel", inventoryAdmin);
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Artikelverwaltung", "Inventur"]);
  });

  it("hides the section without sections.inventory.view", () => {
    renderApp("/start", {
      ...inventoryAdmin,
      permissions: ["sections.articles.view"],
    });
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(within(nav).queryByRole("link", { name: "Inventur" })).toBeNull();
  });

  it("lists Inventuren as the only action in the sidebar", () => {
    renderApp("/inventur", inventoryUser);
    expect(sidebarLinks()).toEqual(["Inventuren"]);
  });

  it("hides Inventuren without inventory.view", () => {
    renderApp("/inventur", {
      ...inventoryUser,
      permissions: ["sections.inventory.view"],
    });
    expect(screen.getByRole("heading", { level: 1, name: "Kein Zugriff" })).toBeTruthy();
  });

  it("lists the section with its sub-entry in the phone menu", async () => {
    setViewport(true);
    renderApp("/inventur", inventoryUser);
    await userEvent.click(screen.getByRole("button", { name: "Menü öffnen" }));
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Inventur", "Inventuren"]);
  });
});

describe("inventory routes", () => {
  beforeEach(() => setViewport(false));

  it.each([
    ["/inventur", "Inventur", "Inventur – KILIAN"],
    [`/inventur/${RUN_ID}`, "Inventur", "Inventur – KILIAN"],
    [`/inventur/${RUN_ID}/auswertung`, "Auswertung", "Auswertung – KILIAN"],
  ])("renders %s with its title and document title", async (path, heading, title) => {
    renderApp(path, inventoryUser);
    expect(screen.getByRole("heading", { level: 1, name: heading })).toBeTruthy();
    await waitFor(() => expect(document.title).toBe(title));
  });

  it.each(["/inventur", `/inventur/${RUN_ID}`, `/inventur/${RUN_ID}/auswertung`])(
    "refuses %s without inventory.view",
    (path) => {
      renderApp(path, noInventory);
      expect(screen.getByRole("heading", { level: 1, name: "Kein Zugriff" })).toBeTruthy();
      expect(screen.queryByRole("heading", { level: 1, name: "Inventur" })).toBeNull();
    },
  );

  it("has no accessibility violations on the run list", async () => {
    renderApp("/inventur", inventoryUser);
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
