// Red until T079 (frontend/src/sections/pos/CustomerBar.tsx) exists: the import fails today.
// Contract: specs/015-customer-management/contracts/ui-routes.md "Kassa" (customer bar: name, "{Rabattstufe} · {p} %",
// "Kunde wechseln", "Entfernen"; replacing asks "Kunde wechseln?" with the text below; locked during a card payment),
// design-guidelines 3p (56 px primary targets), spec US2-2 and US2-8.
//
// Props under test: customer (the basket's snapshot: id, displayName, discountLevelName, discountPercent), locked,
// onRemove(), onReplace(customer: TillCustomer). "Kunde wechseln" opens CustomerSearchDialog inside the bar; a pick asks
// for the confirmation with ConfirmDialog; its confirm button is "Ersetzen" (a decision of this suite, not in ui-routes.md).
import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { axe } from "vitest-axe";
import { afterEach, describe, expect, it, vi } from "vitest";
import { CustomerBar } from "../../../src/sections/pos/CustomerBar";
import { ERIKA, MAX, serveTill } from "./customerTestUtils";
import { json, renderWithAuth } from "./posTestUtils";

const basketCustomer = {
  id: ERIKA.id,
  displayName: "Erika Muster",
  discountLevelName: "Stammkunde",
  discountPercent: 10,
};

function renderBar(options: { locked?: boolean } = {}) {
  const onRemove = vi.fn();
  const onReplace = vi.fn();
  renderWithAuth(
    <CustomerBar
      customer={basketCustomer}
      locked={options.locked ?? false}
      onRemove={onRemove}
      onReplace={onReplace}
    />,
  );
  return { onRemove, onReplace };
}

const changeButton = () => screen.getByRole("button", { name: "Kunde wechseln" });
const removeButton = () => screen.getByRole("button", { name: "Entfernen" });

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("CustomerBar", () => {
  it("shows the name and the level with its percentage", () => {
    renderBar();
    expect(screen.getByText("Erika Muster")).toBeTruthy();
    expect(screen.getByText("Stammkunde · 10 %")).toBeTruthy();
  });

  it("offers Kunde wechseln and Entfernen as primary 56 px targets", () => {
    renderBar();
    expect(changeButton().getAttribute("data-touch")).toBe("primary");
    expect(removeButton().getAttribute("data-touch")).toBe("primary");
  });

  it("removes the customer with Entfernen", async () => {
    const user = userEvent.setup();
    const { onRemove, onReplace } = renderBar();
    await user.click(removeButton());
    expect(onRemove).toHaveBeenCalledTimes(1);
    expect(onReplace).not.toHaveBeenCalled();
  });

  it("disables both actions while a card payment is running", () => {
    renderBar({ locked: true });
    expect((changeButton() as HTMLButtonElement).disabled).toBe(true);
    expect((removeButton() as HTMLButtonElement).disabled).toBe(true);
  });

  it("has no axe violations", async () => {
    renderBar();
    expect((await axe(document.body)).violations).toEqual([]);
  });
});

describe("CustomerBar: replacing the customer", () => {
  it("opens the customer search with Kunde wechseln and asks before replacing", async () => {
    const user = userEvent.setup();
    serveTill({ search: () => json(200, [MAX]) });
    const { onReplace } = renderBar();

    await user.click(changeButton());
    const search = await screen.findByRole("dialog", { name: "Kunde suchen" });
    await user.type(
      within(search).getByLabelText("Name, Adresse, E-Mail, Telefon oder Kartennummer"),
      "Beispiel",
    );
    await user.click(await within(search).findByRole("button", { name: /Max Beispiel/ }));

    const confirm = await screen.findByRole("alertdialog", { name: "Kunde wechseln?" });
    expect(
      within(confirm).getByText(
        "„Erika Muster“ durch „Max Beispiel“ ersetzen? Die Kundenrabatte werden neu berechnet.",
      ),
    ).toBeTruthy();
    expect(onReplace).not.toHaveBeenCalled();

    await user.click(within(confirm).getByRole("button", { name: "Ersetzen" }));
    expect(onReplace).toHaveBeenCalledTimes(1);
    expect(onReplace).toHaveBeenCalledWith(expect.objectContaining({ id: MAX.id }));
  });

  it("keeps the linked customer when the replacement is cancelled", async () => {
    const user = userEvent.setup();
    serveTill({ search: () => json(200, [MAX]) });
    const { onReplace } = renderBar();

    await user.click(changeButton());
    const search = await screen.findByRole("dialog", { name: "Kunde suchen" });
    await user.type(
      within(search).getByLabelText("Name, Adresse, E-Mail, Telefon oder Kartennummer"),
      "Beispiel",
    );
    await user.click(await within(search).findByRole("button", { name: /Max Beispiel/ }));

    const confirm = await screen.findByRole("alertdialog", { name: "Kunde wechseln?" });
    await user.click(within(confirm).getByRole("button", { name: "Abbrechen" }));
    await waitFor(() =>
      expect(screen.queryByRole("alertdialog", { name: "Kunde wechseln?" })).toBeNull(),
    );
    expect(onReplace).not.toHaveBeenCalled();
    expect(screen.getByText("Erika Muster")).toBeTruthy();
  });
});
