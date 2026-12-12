import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { MainNav } from "../../src/shell/MainNav";
import { SessionContext, type CurrentUser } from "../../src/session/sessionContext";
import { allPermissions } from "./shellTestUtils";

const admin: CurrentUser = {
  id: "00000000-0000-0000-0000-000000000001",
  displayName: "Erika Muster",
  role: "Admin",
  permissions: allPermissions,
};

function withSession(ui: React.ReactNode) {
  return (
    <SessionContext.Provider value={{ user: admin, reload: async () => {} }}>
      {ui}
    </SessionContext.Provider>
  );
}

function renderNav(path: string) {
  return render(
    withSession(
      <MemoryRouter initialEntries={[path]}>
        <MainNav />
      </MemoryRouter>,
    ),
  );
}

describe("MainNav", () => {
  it("lists the sections in order with their paths, Kassa after Start", () => {
    renderNav("/start");

    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    const links = within(nav).getAllByRole("link");

    expect(links.map((link) => link.textContent)).toEqual([
      "Start",
      "Kassa",
      "Artikel",
      "Kunden",
      "Admin",
    ]);
    expect(links.map((link) => link.getAttribute("href"))).toEqual([
      "/start",
      "/kassa",
      "/artikel",
      "/kunden",
      "/admin",
    ]);
  });

  it("hides Kunden without sections.customers.view", () => {
    render(
      <SessionContext.Provider
        value={{
          user: {
            ...admin,
            role: "User",
            permissions: ["sections.start.view", "sections.pos.view"] as CurrentUser["permissions"],
          },
          reload: async () => {},
        }}
      >
        <MemoryRouter initialEntries={["/start"]}>
          <MainNav />
        </MemoryRouter>
      </SessionContext.Provider>,
    );
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Start", "Kassa"]);
  });

  it("hides Kassa without sections.pos.view", () => {
    render(
      <SessionContext.Provider
        value={{
          user: { ...admin, role: "User", permissions: ["sections.start.view"] },
          reload: async () => {},
        }}
      >
        <MemoryRouter initialEntries={["/start"]}>
          <MainNav />
        </MemoryRouter>
      </SessionContext.Provider>,
    );
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(
      within(nav)
        .getAllByRole("link")
        .map((link) => link.textContent),
    ).toEqual(["Start"]);
  });

  it("marks only the link of the current route with aria-current", () => {
    renderNav("/artikel");

    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    const [start, , articles, , admin] = within(nav).getAllByRole("link");

    expect(articles?.getAttribute("aria-current")).toBe("page");
    expect(start?.getAttribute("aria-current")).toBeNull();
    expect(admin?.getAttribute("aria-current")).toBeNull();
  });

  it("renders the same links as a menu list and reports a chosen link", async () => {
    const onNavigate = vi.fn();
    render(
      withSession(
        <MemoryRouter initialEntries={["/start"]}>
          <MainNav variant="menu" onNavigate={onNavigate} />
        </MemoryRouter>,
      ),
    );
    const nav = screen.getByRole("navigation", { name: "Hauptmenü" });
    expect(within(nav).getAllByRole("link")).toHaveLength(5);
    await userEvent.click(within(nav).getByRole("link", { name: "Admin" }));
    expect(onNavigate).toHaveBeenCalledOnce();
  });

  it("has no accessibility violations", async () => {
    const { container } = renderNav("/admin");
    const results = await axe(container);
    expect(results.violations).toEqual([]);
  });
});
