import { screen, within } from "@testing-library/react";
import { beforeEach, describe, expect, it } from "vitest";
import { hasPermission } from "../../src/session/hasPermission";
import type { CurrentUser } from "../../src/session/sessionContext";
import { allPermissions, renderApp, setViewport } from "./shellTestUtils";

const base = { id: "00000000-0000-0000-0000-000000000001", displayName: "Erika Muster" };
const admin: CurrentUser = { ...base, role: "Admin", permissions: allPermissions };
const user: CurrentUser = { ...base, role: "User", permissions: ["sections.start.view"] };
const noRole: CurrentUser = { ...base, role: null, permissions: [] };

describe("hasPermission", () => {
  it("mirrors the server rule using user.permissions", () => {
    expect(hasPermission(admin, "sections.admin.view")).toBe(true);
    expect(hasPermission(user, "sections.start.view")).toBe(true);
    expect(hasPermission(user, "sections.articles.view")).toBe(false);
    expect(hasPermission(user, "sections.admin.view")).toBe(false);
    expect(hasPermission(noRole, "sections.start.view")).toBe(false);
  });
});

describe("role-based UI", () => {
  beforeEach(() => setViewport(false));

  it("shows all three tabs to an Admin", () => {
    renderApp("/start", admin);
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((l) => l.textContent),
    ).toEqual(["Start", "Artikelverwaltung", "Admin"]);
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

  it.each(["/admin", "/artikelverwaltung"])(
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

  it.each(["/start", "/admin", "/artikelverwaltung", "/unbekannt"])(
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
