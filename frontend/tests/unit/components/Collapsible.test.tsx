import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { Collapsible } from "../../../src/components/Collapsible";

// Contract (design guidelines 3k): the heading keeps its level and holds one button with the title, `aria-expanded` and
// `aria-controls` (the panel's id); the panel (region labelled by the heading) is `hidden` while collapsed, collapsed on opening.

function renderIt(props: Partial<Parameters<typeof Collapsible>[0]> = {}) {
  return render(
    <Collapsible title="Verlauf" {...props}>
      <p>Inhalt</p>
      <button type="button">Im Panel</button>
    </Collapsible>,
  );
}

describe("Collapsible", () => {
  it("is collapsed on opening: the content is hidden, neither read nor focusable", () => {
    renderIt();

    const toggle = screen.getByRole("button", { name: "Verlauf" });
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    expect(screen.queryByRole("button", { name: "Im Panel" })).toBeNull();
    expect(screen.queryByRole("region")).toBeNull();
    // The content stays mounted (loaded data is kept), only hidden.
    expect(screen.getByText("Inhalt").closest("[hidden]")).not.toBeNull();
  });

  it("keeps the heading level and puts the button inside the heading", () => {
    renderIt();
    expect(screen.getByRole("heading", { level: 2, name: "Verlauf" })).toBeTruthy();
  });

  it("level 3 renders an h3", () => {
    renderIt({ level: 3 });
    expect(screen.getByRole("heading", { level: 3, name: "Verlauf" })).toBeTruthy();
  });

  it("expands and folds on click, aria-controls points at the region labelled by the heading", async () => {
    renderIt();
    const toggle = screen.getByRole("button", { name: "Verlauf" });

    await userEvent.click(toggle);

    expect(toggle.getAttribute("aria-expanded")).toBe("true");
    const region = screen.getByRole("region", { name: "Verlauf" });
    expect(toggle.getAttribute("aria-controls")).toBe(region.id);
    expect(screen.getByText("Inhalt").closest("[hidden]")).toBeNull();

    await userEvent.click(toggle);

    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    expect(screen.queryByRole("region")).toBeNull();
    expect(screen.getByText("Inhalt").closest("[hidden]")).not.toBeNull();
  });

  it("works with the keyboard: Tab focuses the button, Enter and Space toggle it", async () => {
    renderIt();
    const toggle = screen.getByRole("button", { name: "Verlauf" });

    await userEvent.tab();
    expect(document.activeElement).toBe(toggle);
    await userEvent.keyboard("{Enter}");
    expect(toggle.getAttribute("aria-expanded")).toBe("true");
    await userEvent.keyboard(" ");
    expect(toggle.getAttribute("aria-expanded")).toBe("false");
    await userEvent.keyboard(" ");
    expect(toggle.getAttribute("aria-expanded")).toBe("true");
    // The content is reachable by Tab only while expanded.
    await userEvent.tab();
    expect(document.activeElement).toBe(screen.getByRole("button", { name: "Im Panel" }));
  });

  it("can start expanded", () => {
    renderIt({ defaultOpen: true });
    expect(screen.getByRole("button", { name: "Verlauf" }).getAttribute("aria-expanded")).toBe(
      "true",
    );
    expect(screen.getByText("Inhalt")).toBeTruthy();
  });

  it("reports every toggle with the new state", async () => {
    const onToggle = vi.fn();
    renderIt({ onToggle });
    const toggle = screen.getByRole("button", { name: "Verlauf" });

    await userEvent.click(toggle);
    await userEvent.click(toggle);

    expect(onToggle.mock.calls).toEqual([[true], [false]]);
  });

  it("has no axe violations collapsed and expanded", async () => {
    const { container } = renderIt();
    expect((await axe(container)).violations).toEqual([]);

    await userEvent.click(screen.getByRole("button", { name: "Verlauf" }));
    expect((await axe(container)).violations).toEqual([]);
  });
});
