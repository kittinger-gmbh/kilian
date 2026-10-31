import { render, screen } from "@testing-library/react";
import { axe } from "vitest-axe";
import { describe, expect, it } from "vitest";
import { MemoryRouter } from "react-router";
import { IndexTile } from "../../../src/components/IndexTile";
import { TruckIcon } from "../../../src/components/Icons";

function renderTile(countText: string | null) {
  return render(
    <MemoryRouter>
      <IndexTile
        to="/admin/lagerorte"
        icon={<TruckIcon />}
        title="Lagerorte"
        countText={countText}
      />
    </MemoryRouter>,
  );
}

describe("IndexTile", () => {
  it("renders a link with the icon, the title and the count line", () => {
    renderTile("3 aktiv");

    const link = screen.getByRole("link", { name: /Lagerorte/ });
    expect(link.getAttribute("href")).toBe("/admin/lagerorte");
    expect(link.textContent).toContain("3 aktiv");
    expect(link.querySelector("svg")).not.toBeNull();
  });

  it("keeps the count line while the count is not loaded", () => {
    const { container } = renderTile(null);

    const countLine = container.querySelector("[data-testid='index-tile-count']");
    expect(countLine).not.toBeNull();
    expect(countLine?.textContent).toBe("");
  });

  it("has no accessibility violations", async () => {
    const { container } = renderTile("1 aktiv");

    expect((await axe(container)).violations).toEqual([]);
  });
});
