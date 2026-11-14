// Red until T122 (frontend/src/sections/pos/DiscountDialog.tsx) exists: the file is a stub that renders nothing.
// Contract: specs/010-pos-checkout/contracts/ui-routes.md "Transaction discount dialog", spec FR-020, FR-022.
// Props under test (as in the stub): open, subtotalCents, discount, hasReturns, onApply, onClose.
// The apply button's name "Übernehmen" is a decision of this test suite (not in ui-routes.md); de.ts gets it with T122.
import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { describe, expect, it, vi } from "vitest";
import { DiscountDialog } from "../../../src/sections/pos/DiscountDialog";
import type { TransactionDiscount } from "../../../src/sections/pos/basketReducer";
import { eur, renderWithAuth } from "./posTestUtils";

const SUBTOTAL = 3000; // 30,00 €

function renderDialog(
  options: { discount?: TransactionDiscount | null; hasReturns?: boolean } = {},
) {
  const onApply = vi.fn();
  const onClose = vi.fn();
  renderWithAuth(
    <DiscountDialog
      open
      subtotalCents={SUBTOTAL}
      discount={options.discount ?? null}
      hasReturns={options.hasReturns ?? false}
      onApply={onApply}
      onClose={onClose}
    />,
  );
  return { onApply, onClose };
}

/** Types on the number pad that opens from the value field: digits, the decimal comma, then OK. */
async function typeOnPad(user: ReturnType<typeof userEvent.setup>, keys: string[]) {
  for (const key of keys) {
    await user.click(screen.getByRole("button", { name: key }));
  }
  await user.click(screen.getByRole("button", { name: "OK" }));
}

describe("DiscountDialog", () => {
  it("opens as Rabatt auf Verkauf with the segmented choice Betrag or Prozent", () => {
    renderDialog();
    expect(screen.getByRole("alertdialog", { name: "Rabatt auf Verkauf" })).toBeTruthy();
    const group = screen.getByRole("radiogroup");
    expect(within(group).getByRole("radio", { name: "Betrag" })).toBeTruthy();
    expect(within(group).getByRole("radio", { name: "Prozent" })).toBeTruthy();
  });

  it("applies a percentage: 10 % of 30,00 € shows Rabatt 10 % −3,00 € and Summe 27,00 €", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog();
    await user.click(screen.getByRole("radio", { name: "Prozent" }));
    await user.click(screen.getByRole("button", { name: /^Prozent/ }));
    await typeOnPad(user, ["1", "0"]);

    expect(screen.getByText("Zwischensumme").parentElement?.textContent).toContain(eur(30));
    expect(screen.getByText("Rabatt 10 %").parentElement?.textContent).toContain(`−${eur(3)}`);
    expect(screen.getByText("Summe").parentElement?.textContent).toContain(eur(27));

    await user.click(screen.getByRole("button", { name: "Übernehmen" }));
    expect(onApply).toHaveBeenCalledWith({ kind: "percent", percent: 10 });
  });

  it("applies an amount: 5,00 € shows Rabatt 5,00 € and Summe 25,00 €", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog();
    await user.click(screen.getByRole("radio", { name: "Betrag" }));
    await user.click(screen.getByRole("button", { name: /^Betrag/ }));
    await typeOnPad(user, ["5", ",", "0", "0"]);

    expect(screen.getByText("Summe").parentElement?.textContent).toContain(eur(25));
    await user.click(screen.getByRole("button", { name: "Übernehmen" }));
    expect(onApply).toHaveBeenCalledWith({ kind: "amount", cents: 500 });
  });

  it("refuses an amount above the subtotal with a message and keeps the button disabled", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.click(screen.getByRole("radio", { name: "Betrag" }));
    await user.click(screen.getByRole("button", { name: /^Betrag/ }));
    await typeOnPad(user, ["4", "0", ",", "0", "0"]);

    expect(screen.getByRole("alert")).toBeTruthy();
    expect((screen.getByRole("button", { name: "Übernehmen" }) as HTMLButtonElement).disabled).toBe(
      true,
    );
  });

  it("refuses a percentage of 0 or above 100 with a message", async () => {
    const user = userEvent.setup();
    renderDialog();
    await user.click(screen.getByRole("radio", { name: "Prozent" }));
    await user.click(screen.getByRole("button", { name: /^Prozent/ }));
    await typeOnPad(user, ["1", "2", "0"]);

    expect(screen.getByRole("alert")).toBeTruthy();
    expect((screen.getByRole("button", { name: "Übernehmen" }) as HTMLButtonElement).disabled).toBe(
      true,
    );
  });

  it("is disabled with the returns hint when the basket has return lines", () => {
    renderDialog({ hasReturns: true });
    expect(
      screen.getByText("Bei Rücknahmen ist kein Rabatt auf den Verkauf möglich."),
    ).toBeTruthy();
    expect((screen.getByRole("button", { name: "Übernehmen" }) as HTMLButtonElement).disabled).toBe(
      true,
    );
    expect((screen.getByRole("radio", { name: "Prozent" }) as HTMLButtonElement).disabled).toBe(
      true,
    );
  });

  it("removes an existing discount with Entfernen", async () => {
    const user = userEvent.setup();
    const { onApply } = renderDialog({ discount: { kind: "percent", percent: 10 } });
    await user.click(screen.getByRole("button", { name: "Entfernen" }));
    expect(onApply).toHaveBeenCalledWith(null);
  });

  it("has no axe violations", async () => {
    renderDialog();
    expect((await axe(document.body)).violations).toEqual([]);
  });
});
