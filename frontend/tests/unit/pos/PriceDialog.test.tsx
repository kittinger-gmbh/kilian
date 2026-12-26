// Contract: specs/017-kommissionsware/contracts/ui-routes.md "Kassa" (price dialog, messages), spec US3 and FR-027, FR-028.
import { fireEvent, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { PriceDialog, type PriceDialogProps } from "../../../src/sections/pos/PriceDialog";
import { setViewport } from "../shellTestUtils";

const EMPTY = "Bitte einen Preis eingeben.";
const INVALID =
  "Der Preis muss zwischen 0,01 € und 99.999,99 € liegen und darf höchstens zwei Nachkommastellen haben.";
const BELOW =
  "Der Preis ist niedriger als der Rabatt dieser Zeile. Bitte zuerst den Rabatt ändern.";

beforeEach(() => setViewport(false));

function renderDialog(props: Partial<PriceDialogProps> = {}) {
  const onApply = vi.fn();
  const onClose = vi.fn();
  render(
    <PriceDialog open name="Karten, freier Preis" onApply={onApply} onClose={onClose} {...props} />,
  );
  return { onApply, onClose };
}

const field = () => screen.getByRole("textbox", { name: "Preis (brutto)" });
const apply = () => screen.getByRole("button", { name: "Übernehmen" });

async function enter(text: string) {
  const user = userEvent.setup();
  if (text !== "") await user.type(field(), text);
  await user.click(apply());
}

describe("PriceDialog", () => {
  it("names the article and focuses the empty price field", () => {
    renderDialog();
    const dialog = screen.getByRole("dialog", { name: "Preis eingeben" });
    expect(dialog.textContent).toContain("Karten, freier Preis");
    expect(dialog.getAttribute("data-density")).toBe("touch");
    expect((field() as HTMLInputElement).value).toBe("");
    expect(field().getAttribute("inputmode")).toBe("decimal");
    expect(document.activeElement).toBe(field());
  });

  it.each([
    ["4,20", 420],
    ["4.20", 420],
    ["4,2", 420],
    [" 7 ", 700],
    ["0,01", 1],
    ["99999,99", 9_999_999],
  ])("accepts %s", async (text, cents) => {
    const { onApply } = renderDialog();
    await enter(text);
    expect(onApply).toHaveBeenCalledExactlyOnceWith(cents);
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it.each([
    ["", EMPTY],
    ["   ", EMPTY],
    ["0", INVALID],
    ["0,00", INVALID],
    ["-4,20", INVALID],
    ["100000", INVALID],
    ["4,205", INVALID],
    ["1.234,56", INVALID],
    ["vier", INVALID],
  ])("refuses '%s' with a message at the field", async (text, message) => {
    const { onApply } = renderDialog();
    await enter(text);
    expect(screen.getByRole("alert").textContent).toBe(message);
    expect(field().getAttribute("aria-invalid")).toBe("true");
    expect(document.getElementById(field().getAttribute("aria-describedby")!)?.textContent).toBe(
      message,
    );
    expect(document.activeElement).toBe(field());
    expect(onApply).not.toHaveBeenCalled();
  });

  it("refuses an EAN typed by a hardware scanner", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog();
    await user.keyboard("4006381333931{Enter}");
    expect(screen.getByRole("alert").textContent).toBe(INVALID);
    expect(onApply).not.toHaveBeenCalled();
    // The refused text is selected, so the next typing replaces it.
    await user.keyboard("3{Enter}");
    expect(onApply).toHaveBeenCalledExactlyOnceWith(300);
  });

  it("removes the message with the next input", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.click(apply());
    await user.type(field(), "4");
    expect(screen.queryByRole("alert")).toBeNull();
    expect(field().getAttribute("aria-invalid")).not.toBe("true");
  });

  it("shows the message of the caller's check and does not apply", async () => {
    const { onApply } = renderDialog({ check: (cents) => (cents < 300 ? BELOW : null) });
    await enter("2,99");
    expect(screen.getByRole("alert").textContent).toBe(BELOW);
    expect(onApply).not.toHaveBeenCalled();
  });

  it("starts from the current price, selected", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog({ initialCents: 500 });
    const input = field() as HTMLInputElement;
    expect(input.value).toBe("5,00");
    expect([input.selectionStart, input.selectionEnd]).toEqual([0, 4]);
    await user.keyboard("6{Enter}");
    expect(onApply).toHaveBeenCalledExactlyOnceWith(600);
  });

  it("confirms with Enter and cancels with Escape and the button", async () => {
    const user = userEvent.setup();
    const { onApply, onClose } = renderDialog();
    await user.keyboard("4,20{Enter}");
    expect(onApply).toHaveBeenCalledExactlyOnceWith(420);

    // jsdom sends no `cancel` event for Escape, so it is sent here as the browser does.
    fireEvent(screen.getByRole("dialog"), new Event("cancel", { cancelable: true }));
    await user.click(screen.getByRole("button", { name: "Abbrechen" }));
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it("is empty again on the next opening", async () => {
    const user = userEvent.setup();
    const props = { name: "Karten", onApply: vi.fn(), onClose: vi.fn() };
    const view = render(<PriceDialog open {...props} />);
    await user.type(field(), "abc{Enter}");
    view.rerender(<PriceDialog open={false} {...props} />);
    view.rerender(<PriceDialog open {...props} />);
    expect((field() as HTMLInputElement).value).toBe("");
    expect(screen.queryByRole("alert")).toBeNull();
  });

  it("has no axe violation, empty and with a message", async () => {
    const user = userEvent.setup();
    renderDialog();
    expect((await axe(document.body)).violations).toEqual([]);
    await user.click(apply());
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
