import { useState } from "react";
import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { RangeFilter } from "../../../src/components/RangeFilter";

// Contract (specs/008-list-sorting/contracts/ui-routes.md, "Price filter"): in the filter row the range is one text field
// that shows "{von} – {bis}" ("ab {von}", "bis {bis}", the column name while empty); a click opens a small popover with
// the two inputs "Filter {Spalte} von" and "Filter {Spalte} bis"; Escape and a click outside close it. Stacked (phones):
// the two inputs are shown directly with visible labels, no popover.

function Harness({
  stacked = false,
  initial = { from: "", to: "" },
  onSort,
  onClose,
}: {
  stacked?: boolean;
  initial?: { from: string; to: string };
  onSort?: () => void;
  onClose?: () => void;
}) {
  const [from, setFrom] = useState(initial.from);
  const [to, setTo] = useState(initial.to);
  return (
    <>
      <button type="button">Davor</button>
      <RangeFilter
        text="VK"
        fromLabel="VK von"
        toLabel="VK bis"
        from={from}
        to={to}
        onFromChange={setFrom}
        onToChange={setTo}
        stacked={stacked}
        onClose={onClose}
        inputMode="decimal"
        sort={onSort ? { column: "VK brutto", state: "off", onChange: onSort } : undefined}
      />
      <button type="button">Danach</button>
    </>
  );
}

const trigger = () => screen.getByRole("button", { name: /^Filter VK/ });

describe("RangeFilter in the filter row", () => {
  it("shows the column name while empty and no inputs", () => {
    render(<Harness />);
    expect(trigger().textContent).toBe("VK");
    expect(screen.queryByRole("textbox")).toBeNull();
    expect(trigger().getAttribute("aria-expanded")).toBe("false");
  });

  it.each([
    [{ from: "9,90", to: "25" }, "9,90 – 25"],
    [{ from: "9,90", to: "" }, "ab 9,90"],
    [{ from: "", to: "25" }, "bis 25"],
  ])("shows the range %j in the field", (initial, shown) => {
    render(<Harness initial={initial} />);
    expect(trigger().textContent).toBe(shown);
    // The accessible name starts with the visible text's context: "Filter VK" plus the range.
    expect(trigger().getAttribute("aria-label")).toBe(`Filter VK, ${shown}`);
  });

  it("opens a popover with both inputs on click and updates the shown range while typing", async () => {
    const user = userEvent.setup();
    render(<Harness />);

    await user.click(trigger());
    expect(trigger().getAttribute("aria-expanded")).toBe("true");
    const from = screen.getByRole("textbox", { name: "Filter VK von" });
    const to = screen.getByRole("textbox", { name: "Filter VK bis" });
    expect(screen.getByRole("dialog", { name: "Filter VK" })).toBeTruthy();
    expect(document.activeElement).toBe(from);

    await user.type(from, "5");
    await user.type(to, "20");
    expect(trigger().textContent).toBe("5 – 20");
  });

  it("closes with Escape and returns the focus to the field", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(trigger());

    await user.keyboard("{Escape}");

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(document.activeElement).toBe(trigger());
  });

  it("closes with Enter in an input", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(trigger());
    await user.type(screen.getByRole("textbox", { name: "Filter VK von" }), "5{Enter}");

    expect(screen.queryByRole("dialog")).toBeNull();
    expect(trigger().textContent).toBe("ab 5");
  });

  it("tells the page when the popover closes, however it closes", async () => {
    const onClose = vi.fn();
    const user = userEvent.setup();
    render(<Harness onClose={onClose} />);

    await user.click(trigger());
    expect(onClose).not.toHaveBeenCalled();
    await user.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalledTimes(1);
    await user.click(trigger());
    await user.click(screen.getByRole("button", { name: "Danach" }));
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it("closes when the focus leaves, and on a second click on the field", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(trigger());
    await user.click(screen.getByRole("button", { name: "Danach" }));
    expect(screen.queryByRole("dialog")).toBeNull();

    await user.click(trigger());
    expect(screen.getByRole("dialog")).toBeTruthy();
    await user.click(trigger());
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it("keeps the focus inside while tabbing from the field to the inputs", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(trigger());
    await user.tab();
    expect(document.activeElement).toBe(screen.getByRole("textbox", { name: "Filter VK bis" }));
    expect(screen.getByRole("dialog")).toBeTruthy();
  });

  it("puts the sort button beside the field", async () => {
    const onSort = vi.fn();
    const user = userEvent.setup();
    render(<Harness onSort={onSort} />);
    const sort = screen.getByRole("button", { name: "Nach VK brutto aufsteigend sortieren" });
    expect(sort.parentElement).toBe(
      trigger().parentElement?.parentElement ?? trigger().parentElement,
    );
    await user.click(sort);
    expect(onSort).toHaveBeenCalledTimes(1);
  });

  it("has no accessibility violations, closed and open", async () => {
    const user = userEvent.setup();
    const { container } = render(<Harness initial={{ from: "1", to: "2" }} />);
    expect((await axe(container)).violations).toEqual([]);
    await user.click(trigger());
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("RangeFilter stacked (phones)", () => {
  it("shows both inputs with visible labels and no popover", async () => {
    const user = userEvent.setup();
    render(<Harness stacked />);

    expect(screen.getByLabelText("VK von")).toBeTruthy();
    expect(screen.getByLabelText("VK bis")).toBeTruthy();
    expect(screen.queryByRole("dialog")).toBeNull();
    await user.type(screen.getByLabelText("VK von"), "7");
    expect((screen.getByLabelText("VK von") as HTMLInputElement).value).toBe("7");
  });

  it("puts the sort button beside the bis field", () => {
    render(<Harness stacked onSort={() => {}} />);
    const sort = screen.getByRole("button", { name: "Nach VK brutto aufsteigend sortieren" });
    expect(sort.parentElement?.contains(screen.getByLabelText("VK bis"))).toBe(true);
  });
});
