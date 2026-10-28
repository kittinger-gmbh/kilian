import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { axe } from "vitest-axe";
import { ListToolbar } from "../../../src/components/ListToolbar";

function Harness(props: {
  disabled?: boolean;
  disabledReason?: string;
  onAdd?: () => void;
  extra?: boolean;
}) {
  const [search, setSearch] = useState("");
  const [showInactive, setShowInactive] = useState(false);
  return (
    <ListToolbar
      searchLabel="Steuersatz suchen"
      searchPlaceholder="Steuersatz suchen"
      search={search}
      onSearchChange={setSearch}
      showInactive={showInactive}
      onShowInactiveChange={setShowInactive}
      addLabel="Steuersatz hinzufügen"
      onAdd={props.onAdd ?? (() => {})}
      addDisabled={props.disabled}
      addDisabledReason={props.disabledReason}
      extraButtons={
        props.extra ? (
          <>
            <button type="button" aria-label="Alle einklappen" />
            <button type="button" aria-label="Alle ausklappen" />
          </>
        ) : undefined
      }
    />
  );
}

describe("ListToolbar", () => {
  it("has a labelled search input with the placeholder", () => {
    render(<Harness />);
    const search = screen.getByRole("searchbox", { name: "Steuersatz suchen" });
    expect(search.getAttribute("placeholder")).toBe("Steuersatz suchen");
  });

  it("has an off switch Deaktivierte anzeigen that toggles", async () => {
    render(<Harness />);
    const sw = screen.getByRole("switch", { name: "Deaktivierte anzeigen" });
    expect(sw.getAttribute("type")).toBe("checkbox");
    expect((sw as HTMLInputElement).checked).toBe(false);
    await userEvent.click(sw);
    expect((sw as HTMLInputElement).checked).toBe(true);
  });

  it("has an add icon button whose aria-label equals its title and calls onAdd", async () => {
    const onAdd = vi.fn();
    render(<Harness onAdd={onAdd} />);
    const add = screen.getByRole("button", { name: "Steuersatz hinzufügen" });
    expect(add.getAttribute("title")).toBe("Steuersatz hinzufügen");
    await userEvent.click(add);
    expect(onAdd).toHaveBeenCalledTimes(1);
  });

  it("places the add button last, after the switch and extra buttons", () => {
    render(<Harness extra />);
    const labels = screen.getAllByRole("button").map((el) => el.getAttribute("aria-label"));
    expect(labels).toEqual(["Alle einklappen", "Alle ausklappen", "Steuersatz hinzufügen"]);
    const sw = screen.getByRole("switch");
    const first = screen.getByRole("button", { name: "Alle einklappen" });
    expect(sw.compareDocumentPosition(first) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("disabled variant: aria-disabled, focusable, tooltip, no onAdd call", async () => {
    const onAdd = vi.fn();
    render(<Harness disabled disabledReason="Es gibt keinen aktiven Steuersatz." onAdd={onAdd} />);
    const add = screen.getByRole("button", { name: "Steuersatz hinzufügen" });
    expect(add.getAttribute("aria-disabled")).toBe("true");
    expect((add as HTMLButtonElement).disabled).toBe(false);
    expect(add.getAttribute("title")).toBe("Es gibt keinen aktiven Steuersatz.");
    add.focus();
    expect(document.activeElement).toBe(add);
    await userEvent.click(add);
    expect(onAdd).not.toHaveBeenCalled();
  });

  it("has no axe violations", async () => {
    const { container } = render(<Harness extra />);
    expect((await axe(container)).violations).toEqual([]);
  });
});
