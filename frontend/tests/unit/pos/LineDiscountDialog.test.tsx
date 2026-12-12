// Red until T080 (frontend/src/sections/pos/LineDiscountDialog.tsx) exists: the import fails today. The dialog replaces the
// line discount pad of BasketLines (the NumberPad "Rabatt in Euro") with the SegmentedControl "€ | %" of DiscountDialog.
// Contract: specs/015-customer-management/contracts/ui-routes.md "Kassa" (SegmentedControl "€ | %", value field,
// "Übernehmen", "Rabatt entfernen"; entering a value replaces the customer default; 0 removes and keeps none), spec US2-6,
// FR-027, FR-027b; touch density of 3p.
//
// Props under test: open, lineAmountCents (positive, the line amount before the discount), discount (the entered
// discount of the line or null), onApply(discount), onRemove(), onClose().
// The value field is a button whose name starts with the mode sign ("€ eingeben", "% 10 %"); it opens the number pad
// of DiscountDialog (keys 0–9, ",", "OK").
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { LineDiscountDialog } from "../../../src/sections/pos/LineDiscountDialog";
import type { TransactionDiscount } from "../../../src/sections/pos/basketReducer";
import { renderWithAuth } from "./posTestUtils";

const LINE_AMOUNT = 1000; // 10,00 €

function renderDialog(
  options: { discount?: TransactionDiscount | null; lineAmountCents?: number } = {},
) {
  const onApply = vi.fn();
  const onRemove = vi.fn();
  const onClose = vi.fn();
  renderWithAuth(
    <LineDiscountDialog
      open
      lineAmountCents={options.lineAmountCents ?? LINE_AMOUNT}
      discount={options.discount ?? null}
      onApply={onApply}
      onRemove={onRemove}
      onClose={onClose}
    />,
  );
  return { onApply, onRemove, onClose };
}

const modeRadio = (name: "€" | "%") => screen.getByRole("radio", { name });
const valueButton = () => screen.getByRole("button", { name: /^(€|%) / });
const apply = () => screen.getByRole("button", { name: "Übernehmen" });
const applyDisabled = () => (apply() as HTMLButtonElement).disabled;

/** Types on the number pad that opens from the value field: digits, the decimal comma, then OK. */
async function typeOnPad(user: ReturnType<typeof userEvent.setup>, keys: string[]) {
  await user.click(valueButton());
  for (const key of keys) {
    await user.click(screen.getByRole("button", { name: key }));
  }
  await user.click(screen.getByRole("button", { name: "OK" }));
}

describe("LineDiscountDialog", () => {
  it("offers the segmented choice € or % with touch-size targets", () => {
    renderDialog();
    const group = screen.getByRole("radiogroup");
    expect(within(group).getByRole("radio", { name: "€" })).toBeTruthy();
    expect(within(group).getByRole("radio", { name: "%" })).toBeTruthy();
    expect(screen.getByRole("dialog").getAttribute("data-density")).toBe("touch");
  });

  it("shows the entered discount of the line: the mode and its value", () => {
    renderDialog({ discount: { kind: "percent", percent: 10 } });
    expect(modeRadio("%").getAttribute("aria-checked")).toBe("true");
    expect(modeRadio("€").getAttribute("aria-checked")).toBe("false");
    expect(valueButton().textContent).toContain("10 %");
  });

  it("applies a percentage: 15 % replaces the customer default", async () => {
    const user = userEvent.setup();
    const { onApply, onRemove } = renderDialog();
    await user.click(modeRadio("%"));
    await typeOnPad(user, ["1", "5"]);
    await user.click(apply());
    expect(onApply).toHaveBeenCalledWith({ kind: "percent", percent: 15 });
    expect(onRemove).not.toHaveBeenCalled();
  });

  it("applies an amount below the line amount: 8,00 € as entered", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog();
    await user.click(modeRadio("€"));
    await typeOnPad(user, ["8", ",", "0", "0"]);
    await user.click(apply());
    expect(onApply).toHaveBeenCalledWith({ kind: "amount", cents: 800 });
  });

  it("removes the discount with Rabatt entfernen, without applying one", async () => {
    const user = userEvent.setup();
    const { onApply, onRemove } = renderDialog({ discount: { kind: "amount", cents: 500 } });
    await user.click(screen.getByRole("button", { name: "Rabatt entfernen" }));
    expect(onRemove).toHaveBeenCalledTimes(1);
    expect(onApply).not.toHaveBeenCalled();
  });

  it("treats 0 as removal: the line keeps no discount and nothing is applied", async () => {
    const user = userEvent.setup();
    const { onApply, onRemove } = renderDialog({ discount: { kind: "percent", percent: 10 } });
    await user.click(modeRadio("%"));
    await typeOnPad(user, ["0"]);
    await user.click(apply());
    expect(onRemove).toHaveBeenCalledTimes(1);
    expect(onApply).not.toHaveBeenCalled();
  });

  it("refuses a percentage above 100 with a message and keeps Übernehmen disabled", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog();
    await user.click(modeRadio("%"));
    await typeOnPad(user, ["1", "5", "0"]);
    expect(screen.getByRole("alert")).toBeTruthy();
    expect(applyDisabled()).toBe(true);
    expect(onApply).not.toHaveBeenCalled();
  });

  it("refuses a percentage with three decimals (two decimals at most)", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog();
    await user.click(modeRadio("%"));
    await typeOnPad(user, ["1", "0", ",", "1", "2", "3"]);
    expect(screen.getByRole("alert")).toBeTruthy();
    expect(applyDisabled()).toBe(true);
    expect(onApply).not.toHaveBeenCalled();
  });

  it("refuses an amount above the line amount with a message", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog({ lineAmountCents: LINE_AMOUNT });
    await user.click(modeRadio("€"));
    await typeOnPad(user, ["1", "2", ",", "0", "0"]);
    expect(screen.getByRole("alert")).toBeTruthy();
    expect(applyDisabled()).toBe(true);
    expect(onApply).not.toHaveBeenCalled();
  });

  it("has no axe violations", async () => {
    renderDialog({ discount: { kind: "percent", percent: 10 } });
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
