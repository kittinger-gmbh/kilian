import { screen, within } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";
import { hasPermission, type Permission } from "../../src/session/hasPermission";
import type { CurrentUser } from "../../src/session/sessionContext";
import { allPermissions, renderApp, setViewport } from "./shellTestUtils";

const base = { id: "00000000-0000-0000-0000-000000000001", displayName: "Erika Muster" };
const admin: CurrentUser = { ...base, role: "Admin", permissions: allPermissions };
const user: CurrentUser = { ...base, role: "User", permissions: ["sections.start.view"] };
const noRole: CurrentUser = { ...base, role: null, permissions: [] };
const cashier: CurrentUser = {
  ...base,
  role: "User",
  permissions: [
    "sections.start.view",
    "sections.pos.view",
    "pos.sell",
    "registers.view",
  ] as CurrentUser["permissions"],
};

describe("hasPermission", () => {
  it("mirrors the server rule using user.permissions", () => {
    expect(hasPermission(admin, "sections.admin.view")).toBe(true);
    expect(hasPermission(user, "sections.start.view")).toBe(true);
    expect(hasPermission(user, "sections.articles.view")).toBe(false);
    expect(hasPermission(user, "sections.admin.view")).toBe(false);
    expect(hasPermission(noRole, "sections.start.view")).toBe(false);
  });

  it("grants a User the point of sale section, selling and reading registers", () => {
    expect(hasPermission(cashier, "sections.pos.view")).toBe(true);
    expect(hasPermission(cashier, "pos.sell")).toBe(true);
    expect(hasPermission(cashier, "registers.view")).toBe(true);
  });

  it("keeps register management to the Admin", () => {
    expect(hasPermission(admin, "registers.manage")).toBe(true);
    expect(hasPermission(cashier, "registers.manage")).toBe(false);
  });

  it("denies a permission that is not known", () => {
    expect(hasPermission(admin, "pos.refund" as Permission)).toBe(false);
    expect(hasPermission(cashier, "pos.refund" as Permission)).toBe(false);
    expect(hasPermission(noRole, "pos.sell")).toBe(false);
  });
});

describe("role-based UI", () => {
  beforeEach(() => setViewport(false));

  it("shows all tabs to an Admin", () => {
    renderApp("/start", admin);
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((l) => l.textContent),
    ).toEqual(["Start", "Kassa", "Artikel", "Kunden", "Admin"]);
  });

  it("shows Kunden after Artikel to a User with sections.customers.view only", () => {
    renderApp("/start", {
      ...user,
      permissions: ["sections.start.view", "sections.customers.view"],
    });
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((l) => l.textContent),
    ).toEqual(["Start", "Kunden"]);
  });

  it("renders Kein Zugriff on /kunden for a User without customers.view", () => {
    renderApp("/kunden", {
      ...user,
      permissions: ["sections.start.view", "sections.customers.view"],
    });
    expect(screen.getByRole("heading", { name: "Kein Zugriff" })).toBeTruthy();
  });

  it("shows Start and Kassa to a User who may sell", () => {
    renderApp("/start", cashier);
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((l) => l.textContent),
    ).toEqual(["Start", "Kassa"]);
  });

  it("shows only Start to a User", () => {
    renderApp("/start", user);
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((l) => l.textContent),
    ).toEqual(["Start"]);
  });

  it.each(["/admin", "/artikel", "/kunden"])(
    "renders Kein Zugriff in the shell for a User on %s",
    (path) => {
      renderApp(path, user);
      expect(screen.getByRole("heading", { name: "Kein Zugriff" })).toBeTruthy();
      expect(screen.getByText("Sie haben keine Berechtigung für diesen Bereich.")).toBeTruthy();
      expect(screen.getByRole("navigation", { name: "Hauptmenü" })).toBeTruthy();
      expect(screen.queryByRole("heading", { name: "Willkommen, Erika Muster!" })).toBeNull();
    },
  );

  it("renders Admin content for an Admin on /admin", () => {
    renderApp("/admin", admin);
    expect(screen.queryByRole("heading", { name: "Kein Zugriff" })).toBeNull();
  });

  it.each(["/start", "/admin", "/artikel", "/kunden", "/unbekannt"])(
    "renders only Konto nicht freigeschaltet without a role on %s",
    (path) => {
      renderApp(path, noRole);
      expect(screen.getByRole("heading", { name: "Konto nicht freigeschaltet" })).toBeTruthy();
      expect(screen.getByText(/noch nicht freigeschaltet/)).toBeTruthy();
      expect(screen.queryByRole("navigation")).toBeNull();
      expect(screen.getByRole("button", { name: "Abmelden" })).toBeTruthy();
    },
  );
});
