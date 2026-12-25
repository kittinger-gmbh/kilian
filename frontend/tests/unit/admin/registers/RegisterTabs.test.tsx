import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { axe } from "vitest-axe";
import { describe, expect, it } from "vitest";
import { SessionContext, type CurrentUser } from "../../../../src/session/sessionContext";
import { RegisterTabs } from "../../../../src/sections/admin/registers/RegisterTabs";
import { admin } from "../../detailsTestUtils";

// Contract (ui-routes.md "Routes", "Tabs"): links "Stammdaten" | "Fiskalisierung" with `aria-current="page"` on the
// current one (guidelines 3l); users without `fiscal.manage` see no tab bar.

function renderTabs(current: "master" | "fiscal", user: CurrentUser = admin) {
  return render(
    <SessionContext.Provider value={{ user, reload: async () => {} }}>
      <MemoryRouter>
        <RegisterTabs registerId="r1" current={current} />
      </MemoryRouter>
    </SessionContext.Provider>,
  );
}

const withoutFiscal: CurrentUser = {
  ...admin,
  permissions: admin.permissions.filter((p) => p !== "fiscal.manage") as CurrentUser["permissions"],
};

describe("RegisterTabs", () => {
  it("links Stammdaten and Fiskalisierung and marks the current tab", () => {
    renderTabs("fiscal");

    const master = screen.getByRole("link", { name: "Stammdaten" });
    const fiscal = screen.getByRole("link", { name: "Fiskalisierung" });
    expect(master.getAttribute("href")).toBe("/admin/kassen/r1");
    expect(fiscal.getAttribute("href")).toBe("/admin/kassen/r1/fiskalisierung");
    expect(fiscal.getAttribute("aria-current")).toBe("page");
    expect(master.getAttribute("aria-current")).toBeNull();
  });

  it("marks Stammdaten as current on the master data tab", () => {
    renderTabs("master");

    expect(screen.getByRole("link", { name: "Stammdaten" }).getAttribute("aria-current")).toBe(
      "page",
    );
    expect(screen.getByRole("link", { name: "Fiskalisierung" }).getAttribute("aria-current")).toBe(
      null,
    );
  });

  it("shows no tab bar without fiscal.manage", () => {
    const { container } = renderTabs("master", withoutFiscal);

    expect(screen.queryByRole("link", { name: "Fiskalisierung" })).toBeNull();
    expect(screen.queryByRole("link", { name: "Stammdaten" })).toBeNull();
    expect(screen.queryByRole("navigation")).toBeNull();
    expect(container.textContent).toBe("");
  });

  it("has no accessibility violations", async () => {
    const { container } = renderTabs("fiscal");

    expect((await axe(container)).violations).toEqual([]);
  });
});
