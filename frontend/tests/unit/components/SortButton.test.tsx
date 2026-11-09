import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { SortButton } from "../../../src/components/SortButton";

describe("SortButton", () => {
  it.each([
    ["off", "Nach Lieferant aufsteigend sortieren"],
    ["asc", "Nach Lieferant absteigend sortieren"],
    ["desc", "Sortierung nach Lieferant aufheben"],
  ] as const)("names the next action when the state is %s", (state, name) => {
    render(<SortButton column="Lieferant" state={state} onChange={() => {}} />);
    const button = screen.getByRole("button", { name });
    expect(button.getAttribute("title")).toBe(name);
    expect(button.getAttribute("data-state")).toBe(state);
  });

  it("calls onChange on click, Enter and Space", async () => {
    const onChange = vi.fn();
    const user = userEvent.setup();
    render(<SortButton column="Name" state="off" onChange={onChange} />);
    const button = screen.getByRole("button");
    await user.click(button);
    button.focus();
    await user.keyboard("{Enter}");
    await user.keyboard(" ");
    expect(onChange).toHaveBeenCalledTimes(3);
  });

  it("has no accessibility violations in any state", async () => {
    for (const state of ["off", "asc", "desc"] as const) {
      const { container, unmount } = render(
        <SortButton column="Name" state={state} onChange={() => {}} />,
      );
      expect((await axe(container)).violations).toEqual([]);
      unmount();
    }
  });
});
