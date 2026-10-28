import { render, screen, within } from "@testing-library/react";
import { MemoryRouter } from "react-router";
import { describe, expect, it } from "vitest";
import { axe } from "vitest-axe";
import { RelatedLinks } from "../../../src/components/RelatedLinks";

function renderLinks(items: { id: string; to: string; label: string; isActive: boolean }[]) {
  return render(
    <MemoryRouter>
      <RelatedLinks heading="Erlöskonten mit diesem Steuersatz" items={items} />
    </MemoryRouter>,
  );
}

describe("RelatedLinks", () => {
  it("renders an h2 and links to the given paths with a Deaktiviert badge when inactive", async () => {
    const { container } = renderLinks([
      { id: "1", to: "/admin/erloeskonten/1", label: "4020 – Erlöse 20 %", isActive: true },
      { id: "2", to: "/admin/erloeskonten/2", label: "4010 – Alt", isActive: false },
    ]);
    expect(
      screen.getByRole("heading", { level: 2, name: "Erlöskonten mit diesem Steuersatz" }),
    ).toBeTruthy();
    const items = screen.getAllByRole("listitem");
    expect(items).toHaveLength(2);
    expect(
      within(items[0]!).getByRole("link", { name: "4020 – Erlöse 20 %" }).getAttribute("href"),
    ).toBe("/admin/erloeskonten/1");
    expect(within(items[0]!).queryByText("Deaktiviert")).toBeNull();
    expect(within(items[1]!).getByRole("link", { name: "4010 – Alt" }).getAttribute("href")).toBe(
      "/admin/erloeskonten/2",
    );
    const badge = within(items[1]!).getByText("Deaktiviert");
    const link = within(items[1]!).getByRole("link");
    expect(link.compareDocumentPosition(badge) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect((await axe(container)).violations).toEqual([]);
  });

  it("shows Keine. for an empty list", async () => {
    const { container } = renderLinks([]);
    expect(screen.getByText("Keine.")).toBeTruthy();
    expect(screen.queryByRole("list")).toBeNull();
    expect((await axe(container)).violations).toEqual([]);
  });
});
