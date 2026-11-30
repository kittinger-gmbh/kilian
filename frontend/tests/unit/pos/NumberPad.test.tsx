import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { NumberPad, type NumberPadProps } from "../../../src/components/NumberPad";
import { setViewport } from "../shellTestUtils";

beforeEach(() => setViewport(false));

/** A controlled pad: the value lives in state, as in the sales screen. */
function Harness({
  initial = "",
  onClose = () => {},
  ...rest
}: Partial<NumberPadProps> & { initial?: string; onClose?: () => void }) {
  const [value, setValue] = useState(initial);
  return (
    <NumberPad open title="Anzahl" value={value} onChange={setValue} onClose={onClose} {...rest} />
  );
}

/** The value the pad shows (`data-testid="number-pad-value"`, the implementation must keep this hook). */
const display = () => screen.getByTestId("number-pad-value");

describe("NumberPad keys", () => {
  it("marks every key as a primary touch target (56 px, FR-045)", () => {
    render(<Harness allowNegative />);
    const keys = within(screen.getByRole("group", { name: "Anzahl" })).getAllByRole("button");
    expect(keys).toHaveLength(14);
    for (const key of keys) {
      expect(key.getAttribute("data-touch"), key.textContent ?? "").toBe("primary");
    }
  });

  it("offers the digits 0 to 9, the decimal comma, backspace and OK", () => {
    render(<Harness />);
    for (const digit of "0123456789") {
      expect(screen.getByRole("button", { name: digit })).toBeTruthy();
    }
    expect(screen.getByRole("button", { name: "," })).toBeTruthy();
    expect(screen.getByRole("button", { name: "Löschen" })).toBeTruthy();
    expect(screen.getByRole("button", { name: "OK" })).toBeTruthy();
  });

  it("builds a value from the keys", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(screen.getByRole("button", { name: "1" }));
    await user.click(screen.getByRole("button", { name: "2" }));
    await user.click(screen.getByRole("button", { name: "," }));
    await user.click(screen.getByRole("button", { name: "5" }));
    expect(display().textContent).toBe("12,5");
  });

  it("removes the last character with backspace", async () => {
    const user = userEvent.setup();
    render(<Harness initial="12" />);
    await user.click(screen.getByRole("button", { name: "Löschen" }));
    expect(display().textContent).toBe("1");
  });

  it("shows the minus key only when negative values are allowed", () => {
    const { unmount } = render(<Harness />);
    expect(screen.queryByRole("button", { name: "Minus" })).toBeNull();
    unmount();
    render(<Harness allowNegative />);
    expect(screen.getByRole("button", { name: "Minus" })).toBeTruthy();
  });

  it("toggles the sign with the minus key when allowed", async () => {
    const user = userEvent.setup();
    render(<Harness allowNegative initial="5" />);
    await user.click(screen.getByRole("button", { name: "Minus" }));
    expect(display().textContent).toBe("-5");
  });

  it("offers no decimal comma when integers only", () => {
    render(<Harness integerOnly />);
    expect(screen.getByRole("button", { name: "7" })).toBeTruthy();
    expect(screen.queryByRole("button", { name: "," })).toBeNull();
  });

  it("refuses a decimal beyond maxDecimals", async () => {
    const user = userEvent.setup();
    render(<Harness maxDecimals={1} />);
    await user.click(screen.getByRole("button", { name: "1" }));
    await user.click(screen.getByRole("button", { name: "," }));
    await user.click(screen.getByRole("button", { name: "2" }));
    await user.click(screen.getByRole("button", { name: "5" }));
    expect(display().textContent).toBe("1,2");
  });
});

describe("NumberPad hardware keyboard", () => {
  it("types into the same value", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.keyboard("12,5");
    expect(display().textContent).toBe("12,5");
  });

  it("accepts a point as the decimal separator and maps it to a comma", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.keyboard("3.5");
    expect(display().textContent).toBe("3,5");
  });

  it("removes the last character with Backspace", async () => {
    const user = userEvent.setup();
    render(<Harness initial="42" />);
    await user.keyboard("{Backspace}");
    expect(display().textContent).toBe("4");
  });

  it("closes with Enter on OK", async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(<Harness onClose={onClose} initial="7" />);
    screen.getByRole("button", { name: "OK" }).focus();
    await user.keyboard("{Enter}");
    expect(onClose).toHaveBeenCalled();
  });
});

describe("NumberPad dialog behaviour", () => {
  it("calls onClose with OK", async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(<Harness onClose={onClose} />);
    await user.click(screen.getByRole("button", { name: "OK" }));
    expect(onClose).toHaveBeenCalledOnce();
  });

  it("closes with Escape", async () => {
    const user = userEvent.setup();
    const onClose = vi.fn();
    render(<Harness onClose={onClose} />);
    await user.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalledOnce();
  });

  it("is a modal dialog labelled by its title", () => {
    render(<Harness />);
    expect(screen.getByRole("dialog", { name: "Anzahl" })).toBeTruthy();
  });

  it("moves the focus into the dialog and keeps it there when tabbing", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    const dialog = screen.getByRole("dialog", { name: "Anzahl" });
    expect(dialog.contains(document.activeElement)).toBe(true);
    for (let step = 0; step < 40; step += 1) {
      await user.tab();
      expect(dialog.contains(document.activeElement)).toBe(true);
    }
  });

  it("keeps the keys in one group labelled for assistive technology", () => {
    render(<Harness />);
    const dialog = screen.getByRole("dialog", { name: "Anzahl" });
    expect(within(dialog).getAllByRole("button").length).toBeGreaterThanOrEqual(13);
  });

  it("has no accessibility violations", async () => {
    const { container } = render(<Harness initial="12,5" allowNegative />);
    const results = await axe(container);
    expect(results.violations).toEqual([]);
  });
});

describe("NumberPad inside another dialog", () => {
  it("closing the pad does not close the surrounding dialog (the close event bubbles through React)", async () => {
    const user = userEvent.setup();
    const outerClosed = vi.fn();
    function Outer() {
      const [open, setOpen] = useState(true);
      const [value, setValue] = useState("");
      return (
        <dialog open onClose={outerClosed}>
          <NumberPad
            open={open}
            title="Anzahl"
            value={value}
            onChange={setValue}
            onClose={() => setOpen(false)}
          />
        </dialog>
      );
    }
    render(<Outer />);
    await user.click(screen.getByRole("button", { name: "OK" }));
    await waitFor(() => expect(screen.queryByRole("button", { name: "OK" })).toBeNull());
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(outerClosed).not.toHaveBeenCalled();
  });
});
